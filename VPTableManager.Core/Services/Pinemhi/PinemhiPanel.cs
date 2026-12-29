using System.Globalization;
using System.Text.RegularExpressions;

namespace VPTableManager.Services;

/// <summary>
/// The script block that draws PINemHi's downloaded leaderboards on the panel flasher
/// (<see cref="PinemhiTable"/>), with a 5x7 pixel font on its script DMD, one board at a time. It goes into the
/// script copy <see cref="VrRoomSwitch"/> plays beside the table, for VR launches only.
/// </summary>
public static partial class PinemhiPanel
{
    const string BlockStart = "' VP Table Manager: PINemHi leaderboard panel (begin)";
    const string BlockEnd = "' VP Table Manager: PINemHi leaderboard panel (end)";
    const string CallMarker = "' VP Table Manager: PINemHi leaderboard panel (call)";

    /// <summary>What the block needs: where PINemHi is, the ROM, and where the panel stands.</summary>
    public sealed record Spec(
        string Dir,
        string Rom,
        bool Right,
        PinemhiTable.Geometry Table,
        string Flasher = PinemhiTable.PanelName
    );

    /// <summary>The script with the block for <paramref name="spec"/>, or without any when it's null.</summary>
    public static string WithScript(string script, Spec? spec)
    {
        script = Without(script, CallMarker, BlockStart, BlockEnd);
        script = Without(
            script,
            LegacyNames.Old(CallMarker),
            LegacyNames.Old(BlockStart),
            LegacyNames.Old(BlockEnd)
        );
        if (spec == null)
        {
            return script;
        }

        static string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        static string Quoted(string v)
        {
            var text = "\"" + v.Replace("\"", "\"\"") + "\"";
            // The .vbs is written byte per character: others go in by their code.
            return string.Concat(
                text.Select(c => char.IsAscii(c) ? c.ToString() : $"\" & ChrW({(int)c}) & \"")
            );
        }

        var block = Block
            .ReplaceLineEndings("\r\n")
            .Replace(PinemhiTable.PanelName, spec.Flasher)
            .Replace("{ROOT}", Quoted(Path.TrimEndingDirectorySeparator(spec.Dir)))
            .Replace("{ROM}", Quoted(spec.Rom))
            // Beside the table, level with the backbox; turned to the player, and leaned back against the
            // table's slope so the turned panel doesn't look crooked.
            .Replace("{X}", N(spec.Right ? spec.Table.Width + 600 : -600))
            .Replace("{Y}", N(MathF.Round(spec.Table.Length * 0.55f)))
            .Replace("{ROTX}", N(-90 + spec.Table.Slope))
            .Replace("{ROTY}", spec.Right ? "-40" : "40");

        var optionExplicit = OptionExplicit().Match(script);
        var at = optionExplicit.Success ? optionExplicit.Index + optionExplicit.Length : 0;
        var head = script[..at];
        if (head.Length > 0 && !head.EndsWith('\n'))
        {
            head += "\r\n";
        }

        return head
            + $"VptmPinemhiStart {CallMarker}\r\n"
            + script[at..]
            + "\r\n"
            + BlockStart
            + "\r\n"
            + block
            + "\r\n"
            + BlockEnd;
    }

    static string Without(string script, string callMarker, string blockStart, string blockEnd)
    {
        var call = script.IndexOf(callMarker, StringComparison.Ordinal);
        if (call >= 0)
        {
            var lineStart = script.LastIndexOf('\n', call) + 1;
            var lineEnd = script.IndexOf('\n', call);
            script = script[..lineStart] + (lineEnd < 0 ? "" : script[(lineEnd + 1)..]);
        }

        var start = script.IndexOf(blockStart, StringComparison.Ordinal);
        var end = start < 0 ? -1 : script.IndexOf(blockEnd, start, StringComparison.Ordinal);
        if (start < 0 || end < 0)
        {
            return script;
        }

        var after = end + blockEnd.Length;
        // The line break put before the block goes too.
        var before =
            start >= 2 && script.AsSpan(start - 2, 2).SequenceEqual("\r\n") ? start - 2 : start;
        return script[..before] + script[after..];
    }

    [GeneratedRegex(
        @"^[ \t]*Option[ \t]+Explicit[^\r\n]*\r?\n?",
        RegexOptions.IgnoreCase | RegexOptions.Multiline
    )]
    private static partial Regex OptionExplicit();

    // Errors are ignored throughout: an error at a script's top level would stop the table's own script.
    const string Block = """
Dim VptmPmRoot, VptmPmRom
Const VptmPmW = 252
Const VptmPmH = 120
Dim VptmPmFso, VptmPmBoards, VptmPmIndex, VptmPmTicks, VptmPmFont, VptmPmReady, VptmPmCount
Dim VptmPmFrames ' sized when loaded: the panel starts before a line down here has run

Sub VptmPinemhiStart()
	On Error Resume Next
	VptmPmReady = False
	VptmPmRoot = {ROOT}
	VptmPmRom = {ROM}
	Set VptmPmFso = CreateObject("Scripting.FileSystemObject")
	VptmPmFont = "0000000000" & "00005F0000" & "0007000700" & "147F147F14" & "242A7F2A12" & "2313086462" & "3649552250" & "0005030000" & _
		"001C224100" & "0041221C00" & "14083E0814" & "08083E0808" & "0050300000" & "0808080808" & "0060600000" & "2010080402" & _
		"3E5149453E" & "00427F4000" & "4261514946" & "2141454B31" & "1814127F10" & "2745454539" & "3C4A494930" & "0171090503" & _
		"3649494936" & "064949291E" & "0036360000" & "0056360000" & "0814224100" & "1414141414" & "0041221408" & "0201510906" & _
		"324979413E" & "7E1111117E" & "7F49494936" & "3E41414122" & "7F4141221C" & "7F49494941" & "7F09090901" & "3E4149497A" & _
		"7F0808087F" & "00417F4100" & "2040413F01" & "7F08142241" & "7F40404040" & "7F020C027F" & "7F0408107F" & "3E4141413E" & _
		"7F09090906" & "3E4151215E" & "7F09192946" & "4649494931" & "01017F0101" & "3F4040403F" & "1F2040201F" & "3F4038403F" & _
		"6314081463" & "0708700807" & "6151494543" & "007F414100" & "0204081020" & "0041417F00" & "0402010204" & "4040404040" & _
		"0001020400" & "2054545478" & "7F48444438" & "3844444420" & "384444487F" & "3854545418" & "087E090102" & "0C5252523E" & _
		"7F08040478" & "00447D4000" & "2040443D00" & "7F10284400" & "00417F4000" & "7C04180478" & "7C08040478" & "3844444438" & _
		"7C14141408" & "081414187C" & "7C08040408" & "4854545420" & "043F444020" & "3C4040207C" & "1C2040201C" & "3C4030403C" & _
		"4428102844" & "0C5050503C" & "4464544C44" & "0008364100" & "00007F0000" & "0041360800" & "1008081008"
	VptmPmBoards = Array("TOP10_Personal", "TOP10_Personal_5min", "TOP10_Personal_Specials", "TOP10_Best", "TOP10_Best_5min", "TOP10_Friends", "TOP10_Friends_5min", "TOP10_Cup", "TOP10_Cup_5min")
	VptmPmIndex = 0
	VptmPmTicks = 0
	VptmPmLoad
	With VptmPinemhiPanel
		.DMDWidth = VptmPmW
		.DMDHeight = VptmPmH
		.X = {X}
		.Y = {Y}
		.Height = 825
		.RotX = {ROTX}
		.RotY = {ROTY}
		.RotZ = 0
		.Color = RGB(255, 40, 40)
		.AddBlend = True
		.Visible = True
		.TimerInterval = 600
		.TimerEnabled = True
	End With
	VptmPmReady = True
	VptmPmNext
End Sub

Sub VptmPinemhiPanel_Timer()
	On Error Resume Next
	If Not VptmPmReady Then Exit Sub
	VptmPmTicks = VptmPmTicks + 1
	If VptmPmTicks > 10 Then
		VptmPmTicks = 0
		VptmPmNext
	End If
End Sub

Function VptmPmRead(board)
	On Error Resume Next
	Dim path, ts
	VptmPmRead = ""
	If InStr(1, board, "Cup", 1) > 0 Then
		path = VptmPmRoot & "\PINemHi LeaderBoard\" & board & "\cup.txt"
	Else
		path = VptmPmRoot & "\PINemHi LeaderBoard\" & board & "\" & VptmPmRom & ".txt"
	End If
	If Not VptmPmFso.FileExists(path) Then Exit Function
	Set ts = VptmPmFso.OpenTextFile(path, 1)
	If Not ts.AtEndOfStream Then VptmPmRead = ts.ReadAll()
	ts.Close
End Function

' Every board is drawn once, while the table loads: drawing during play would drop frames, and they don't change.
Sub VptmPmLoad()
	On Error Resume Next
	Dim i, txt
	VptmPmCount = 0
	ReDim VptmPmFrames(8)
	For i = 0 To UBound(VptmPmBoards)
		txt = VptmPmRead(VptmPmBoards(i))
		If Trim(txt) <> "" Then
			VptmPmFrames(VptmPmCount) = VptmPmDraw(txt)
			VptmPmCount = VptmPmCount + 1
		End If
	Next
	If VptmPmCount = 0 Then
		VptmPmFrames(0) = VptmPmDraw("PINEMHI LEADERBOARD" & vbLf & vbLf & "NO SCORES YET FOR " & VptmPmRom)
		VptmPmCount = 1
	End If
End Sub

Sub VptmPmNext()
	On Error Resume Next
	VptmPinemhiPanel.DMDWidth = VptmPmW
	VptmPinemhiPanel.DMDHeight = VptmPmH
	VptmPinemhiPanel.DMDPixels = VptmPmFrames(VptmPmIndex)
	VptmPmIndex = (VptmPmIndex + 1) Mod VptmPmCount
End Sub

' 5x7 pixel font in 6x8 cells: 42 columns, 15 rows.
Function VptmPmDraw(txt)
	On Error Resume Next
	Dim px(), lines, ln, row, cx, i, code, g, c, r, colbits, x0, y0
	ReDim px(VptmPmW * VptmPmH - 1)
	For i = 0 To VptmPmW * VptmPmH - 1
		px(i) = 0
	Next
	lines = Split(Replace(txt, vbCr, ""), vbLf)
	For row = 0 To UBound(lines)
		If row >= 15 Then Exit For
		ln = lines(row)
		For cx = 1 To Len(ln)
			If cx > 42 Then Exit For
			code = Asc(Mid(ln, cx, 1))
			If code < 32 Or code > 126 Then code = 63
			g = Mid(VptmPmFont, (code - 32) * 10 + 1, 10)
			x0 = (cx - 1) * 6
			y0 = row * 8
			For c = 0 To 4
				colbits = CLng("&H" & Mid(g, c * 2 + 1, 2))
				For r = 0 To 6
					If ((colbits \ (2 ^ r)) Mod 2) = 1 Then px((y0 + r) * VptmPmW + x0 + c) = 100
				Next
			Next
		Next
	Next
	VptmPmDraw = px
End Function
""";
}
