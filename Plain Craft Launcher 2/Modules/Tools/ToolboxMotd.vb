Imports System.Runtime.CompilerServices
Imports System.Windows.Documents
Imports System.Windows.Media
Imports System.Windows.Threading

''' <summary>
''' 将 Minecraft 的 § 颜色/格式代码渲染为 WPF 文本。支持 16 色、#RRGGBB、
''' §x 扩展十六进制颜色、粗体、斜体、下划线、删除线与 §k 随机字符。
''' </summary>
Public NotInheritable Class ToolboxMotdRenderer

    Private Const RandomCharacters As String = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789!@#$%^&*()"
    Private Shared ReadOnly SharedRandom As New Random()
    Private Shared ReadOnly States As New ConditionalWeakTable(Of TextBlock, ObfuscationState)()
    Private Shared ReadOnly Palette As Dictionary(Of Char, Color) = BuildPalette()

    Private Class ObfuscationState
        Public ReadOnly Ticker As New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(90)}
        Public ReadOnly Runs As New List(Of Run)()

        Public Sub New()
            AddHandler Ticker.Tick, AddressOf Tick
        End Sub

        Public Sub StopTicking()
            Ticker.Stop()
            Runs.Clear()
        End Sub

        Private Sub Tick(sender As Object, e As EventArgs)
            If Runs.Count = 0 Then
                Ticker.Stop()
                Return
            End If
            For Each Item As Run In Runs
                Dim Length As Integer = Item.Text.Length
                If Length <= 0 Then Continue For
                Dim Builder As New StringBuilder(Length)
                For Index As Integer = 1 To Length
                    Builder.Append(RandomCharacters(SharedRandom.Next(RandomCharacters.Length)))
                Next
                Item.Text = Builder.ToString()
            Next
        End Sub
    End Class

    Private Sub New()
    End Sub

    Private Shared Function BuildPalette() As Dictionary(Of Char, Color)
        Return New Dictionary(Of Char, Color) From {
            {"0"c, Color.FromRgb(&H0, &H0, &H0)},
            {"1"c, Color.FromRgb(&H0, &H0, &HAA)},
            {"2"c, Color.FromRgb(&H0, &HAA, &H0)},
            {"3"c, Color.FromRgb(&H0, &HAA, &HAA)},
            {"4"c, Color.FromRgb(&HAA, &H0, &H0)},
            {"5"c, Color.FromRgb(&HAA, &H0, &HAA)},
            {"6"c, Color.FromRgb(&HFF, &HAA, &H0)},
            {"7"c, Color.FromRgb(&HAA, &HAA, &HAA)},
            {"8"c, Color.FromRgb(&H55, &H55, &H55)},
            {"9"c, Color.FromRgb(&H55, &H55, &HFF)},
            {"a"c, Color.FromRgb(&H55, &HFF, &H55)},
            {"b"c, Color.FromRgb(&H55, &HFF, &HFF)},
            {"c"c, Color.FromRgb(&HFF, &H55, &H55)},
            {"d"c, Color.FromRgb(&HFF, &H55, &HFF)},
            {"e"c, Color.FromRgb(&HFF, &HFF, &H55)},
            {"f"c, Color.FromRgb(&HFF, &HFF, &HFF)}
        }
    End Function

    Public Shared Sub StopAnimation(Target As TextBlock)
        If Target Is Nothing Then Return
        Dim State As ObfuscationState = Nothing
        If States.TryGetValue(Target, State) Then State.StopTicking()
    End Sub

    Public Shared Sub Render(Target As TextBlock, Motd As String)
        If Target Is Nothing Then Return
        Dim State As ObfuscationState = States.GetValue(Target, Function(Key) New ObfuscationState())
        State.StopTicking()
        Target.Inlines.Clear()
        If String.IsNullOrEmpty(Motd) Then Return

        Dim CurrentColor As Color = Palette("f"c)
        Dim CurrentBrush As Brush = FrozenBrush(CurrentColor)
        Dim IsBold As Boolean = False
        Dim IsItalic As Boolean = False
        Dim IsUnderline As Boolean = False
        Dim IsStrike As Boolean = False
        Dim IsObfuscated As Boolean = False
        Dim Buffer As New StringBuilder()

        Dim Flush =
            Sub()
                If Buffer.Length = 0 Then Return
                Dim Content As String = Buffer.ToString()
                Buffer.Clear()
                Dim Item As New Run(Content) With {
                    .Foreground = CurrentBrush,
                    .FontWeight = If(IsBold, FontWeights.Bold, FontWeights.Normal),
                    .FontStyle = If(IsItalic, FontStyles.Italic, FontStyles.Normal)
                }
                If IsUnderline OrElse IsStrike Then
                    Dim Decorations As New TextDecorationCollection()
                    If IsUnderline Then
                        For Each Decoration As TextDecoration In System.Windows.TextDecorations.Underline
                            Decorations.Add(Decoration)
                        Next
                    End If
                    If IsStrike Then
                        For Each Decoration As TextDecoration In System.Windows.TextDecorations.Strikethrough
                            Decorations.Add(Decoration)
                        Next
                    End If
                    Item.TextDecorations = Decorations
                End If
                Target.Inlines.Add(Item)
                If IsObfuscated Then State.Runs.Add(Item)
            End Sub

        Dim ResetFormats =
            Sub()
                IsBold = False
                IsItalic = False
                IsUnderline = False
                IsStrike = False
                IsObfuscated = False
            End Sub

        Dim Index As Integer = 0
        While Index < Motd.Length
            Dim Character As Char = Motd(Index)
            If Character = ControlChars.Cr Then
                Index += 1
                Continue While
            End If
            If Character = ControlChars.Lf Then
                Flush()
                Target.Inlines.Add(New LineBreak())
                Index += 1
                Continue While
            End If
            If Character <> "§"c OrElse Index + 1 >= Motd.Length Then
                Buffer.Append(Character)
                Index += 1
                Continue While
            End If

            Flush()
            Dim Code As Char = Char.ToLowerInvariant(Motd(Index + 1))
            If Code = "#"c AndAlso Index + 7 < Motd.Length Then
                Dim HexText As String = Motd.Substring(Index + 2, 6)
                Dim Parsed As Color
                If TryParseHexColor(HexText, Parsed) Then
                    CurrentColor = Parsed
                    CurrentBrush = FrozenBrush(Parsed)
                    ResetFormats()
                    Index += 8
                    Continue While
                End If
            ElseIf Code = "x"c AndAlso Index + 13 < Motd.Length Then
                Dim Digits As New StringBuilder(6)
                Dim Valid As Boolean = True
                For Part As Integer = 0 To 5
                    Dim Marker As Integer = Index + 2 + Part * 2
                    If Motd(Marker) <> "§"c Then
                        Valid = False
                        Exit For
                    End If
                    Digits.Append(Motd(Marker + 1))
                Next
                Dim Parsed As Color
                If Valid AndAlso TryParseHexColor(Digits.ToString(), Parsed) Then
                    CurrentColor = Parsed
                    CurrentBrush = FrozenBrush(Parsed)
                    ResetFormats()
                    Index += 14
                    Continue While
                End If
            ElseIf Palette.ContainsKey(Code) Then
                CurrentColor = Palette(Code)
                CurrentBrush = FrozenBrush(CurrentColor)
                ResetFormats()
                Index += 2
                Continue While
            Else
                Select Case Code
                    Case "l"c : IsBold = True
                    Case "o"c : IsItalic = True
                    Case "n"c : IsUnderline = True
                    Case "m"c : IsStrike = True
                    Case "k"c : IsObfuscated = True
                    Case "r"c
                        ResetFormats()
                        CurrentColor = Palette("f"c)
                        CurrentBrush = FrozenBrush(CurrentColor)
                End Select
                Index += 2
                Continue While
            End If
            ' 不合法的 § 序列按普通文本保留。
            Buffer.Append(Character)
            Index += 1
        End While
        Flush()
        If State.Runs.Count > 0 Then State.Ticker.Start()
    End Sub

    Private Shared Function FrozenBrush(Color As Color) As Brush
        Dim Brush As New SolidColorBrush(Color)
        Brush.Freeze()
        Return Brush
    End Function

    Private Shared Function TryParseHexColor(Text As String, ByRef Result As Color) As Boolean
        If Text.Length <> 6 Then Return False
        Dim Value As Integer
        If Not Integer.TryParse(Text, Globalization.NumberStyles.HexNumber, Globalization.CultureInfo.InvariantCulture, Value) Then Return False
        Result = Color.FromRgb(CByte((Value >> 16) And &HFF), CByte((Value >> 8) And &HFF), CByte(Value And &HFF))
        Return True
    End Function

End Class
