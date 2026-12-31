using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;

namespace VPTableManager.Services;

// The shortcut past the search. The machine's memory is somewhere else every run, but PinMAME reaches it through a
// pointer variable, which sits at the same place in its DLL every time. Once the memory has been found, that variable
// is looked for and remembered, per kind of machine; a new build of the DLL is learned again.
public sealed partial class LiveScores
{
    /// <summary>A pointer to the machine's memory, at <paramref name="Offset"/> into a PinMAME DLL.</summary>
    sealed record Pointer(string Module, long Size, DateTime Built, long Offset);

    static string PointersPath => Path.Combine(AppSettings.DataDir, "live-scores.json");

    static Dictionary<string, List<Pointer>> Pointers()
    {
        try
        {
            return File.Exists(PointersPath)
                ? JsonSerializer.Deserialize<Dictionary<string, List<Pointer>>>(
                    File.ReadAllText(PointersPath)
                ) ?? []
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    void Remember(List<Pointer> found)
    {
        try
        {
            var all = Pointers();
            if (found.Count > 0)
            {
                all[machine] = found;
            }
            else if (!all.Remove(machine))
            {
                return;
            }

            SafeFile.WriteAllText(
                PointersPath,
                JsonSerializer.Serialize(all, JsonDefaults.Indented)
            );
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            log("couldn't remember where the score is: " + e.Message);
        }
    }

    static IEnumerable<ProcessModule> Emulator(Process vpx)
    {
        vpx.Refresh();
        return vpx
            .Modules.Cast<ProcessModule>()
            .Where(m => m.ModuleName.Contains("pinmame", StringComparison.OrdinalIgnoreCase));
    }

    static (long Size, DateTime Built) BuildOf(ProcessModule m)
    {
        var file = new FileInfo(m.FileName);
        return (file.Length, file.LastWriteTimeUtc);
    }

    /// <summary>The memory a remembered pointer leads to, when what's there is like the saved one.</summary>
    [SupportedOSPlatform("windows")]
    nint? Follow(Process vpx, nint handle, List<Pointer> remembered)
    {
        try
        {
            var value = new byte[8];
            var memory = new byte[nv.Length];
            foreach (var module in Emulator(vpx))
            {
                var build = BuildOf(module);
                foreach (var p in remembered)
                {
                    if (
                        p.Module.Equals(module.ModuleName, StringComparison.OrdinalIgnoreCase)
                        && (p.Size, p.Built) == build
                        && ReadProcessMemory(
                            handle,
                            module.BaseAddress + (nint)p.Offset,
                            value,
                            value.Length,
                            out _
                        )
                    )
                    {
                        var at = (nint)BitConverter.ToInt64(value);
                        if (
                            at != 0
                            && ReadProcessMemory(handle, at, memory, memory.Length, out _)
                            && Alike(memory, nv) > nv.Length / 2
                        )
                        {
                            return at;
                        }
                    }
                }
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            // the process is going, or its modules can't be listed: the search is still there
        }

        return null;
    }

    /// <summary>Where PinMAME's DLLs hold the address of this memory.</summary>
    [SupportedOSPlatform("windows")]
    static List<Pointer> PointersTo(Process vpx, nint handle, nint address)
    {
        List<Pointer> found = [];
        try
        {
            foreach (var module in Emulator(vpx))
            {
                var (size, built) = BuildOf(module);
                var image = new byte[module.ModuleMemorySize];
                for (var at = 0; at < image.Length; at += 0x1000)
                {
                    // A page at a time: one that can't be read doesn't lose the rest.
                    var page = new byte[Math.Min(0x1000, image.Length - at)];
                    if (
                        ReadProcessMemory(handle, module.BaseAddress + at, page, page.Length, out _)
                    )
                    {
                        page.CopyTo(image, at);
                    }
                }

                var words = MemoryMarshal.Cast<byte, long>(image);
                for (var i = 0; i < words.Length && found.Count < 4; i++)
                {
                    if (words[i] == address)
                    {
                        found.Add(new(module.ModuleName, size, built, i * 8L));
                    }
                }
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            // as in Follow
        }

        return found;
    }
}
