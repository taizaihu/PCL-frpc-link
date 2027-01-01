Imports System.Globalization
Imports System.IO
Imports System.Windows.Media.Imaging
Imports PCLCS.Minecraft

Public Module InvitePostcard
    Private Function ThemeBrush(Key As String, Fallback As Color) As SolidColorBrush
        Return If(TryCast(Application.Current?.TryFindResource(Key), SolidColorBrush), New SolidColorBrush(Fallback))
    End Function

    Public Sub Show(Owner As Window, Code As String, GameVersion As String)
        If String.IsNullOrWhiteSpace(Code) Then Return
        Dim World As MuseumWorld = Nothing
        Dim Cover As BitmapSource = Nothing
        Dim CoverIsIcon As Boolean
        If WorldMuseum.IsEnabled Then
            Try
                World = WorldMuseum.GetPinnedWorld()
                Cover = WorldMuseum.LoadCover(World, 1400, CoverIsIcon)
            Catch ex As Exception
                Logger.Warn(ex, "读取明信片的世界封面失败")
            End Try
        End If
        Dim Card As BitmapSource
        Try
            Card = Render(Code, World, Cover, CoverIsIcon, GameVersion)
        Catch ex As Exception
            Hint("明信片生成失败。", HintType.Red)
            Logger.Warn(ex, "生成联机明信片失败")
            Return
        End Try
        Dim Preview As New Window With {
            .Title = "联机明信片", .Width = 760, .Height = 520, .MinWidth = 480, .MinHeight = 360,
            .WindowStartupLocation = WindowStartupLocation.CenterOwner, .ShowInTaskbar = False
        }
        If Owner IsNot Nothing Then Preview.Owner = Owner
        Preview.SetResourceReference(Control.BackgroundProperty, "ColorBrush7")
        Dim Layout As New DockPanel With {.Margin = New Thickness(14)}
        Dim Actions As New WrapPanel With {.HorizontalAlignment = HorizontalAlignment.Right, .Margin = New Thickness(0, 10, 0, 0)}
        DockPanel.SetDock(Actions, Dock.Bottom)
        Layout.Children.Add(Actions)
        Dim Save As New MyButton With {.Text = "保存 PNG", .ColorType = MyButton.ColorState.Highlight,
            .Padding = New Thickness(14, 6, 14, 6), .Margin = New Thickness(0, 0, 8, 0)}
        AddHandler Save.Click,
            Sub()
                Dim Dialog As New Microsoft.Win32.SaveFileDialog With {
                    .Title = "保存联机明信片", .FileName = "PCL-联机明信片", .DefaultExt = ".png",
                    .Filter = "PNG 图片|*.png", .OverwritePrompt = True
                }
                If Dialog.ShowDialog(Preview) <> True Then Return
                Try
                    SavePng(Card, Dialog.FileName)
                    Save.Text = "已保存"
                Catch ex As Exception
                    MessageBox.Show(Preview, "无法保存这张明信片。请检查目标目录及文件权限。", "保存失败")
                    Logger.Warn(ex, "保存联机明信片失败")
                End Try
            End Sub
        Actions.Children.Add(Save)
        Dim Copy As New MyButton With {.Text = "复制邀请码", .Padding = New Thickness(14, 6, 14, 6), .Margin = New Thickness(0, 0, 8, 0)}
        AddHandler Copy.Click, Sub() ClipboardSet(Code, False)
        Actions.Children.Add(Copy)
        Dim ClosePreview As New MyButton With {.Text = "关闭", .Padding = New Thickness(14, 6, 14, 6)}
        AddHandler ClosePreview.Click, Sub() Preview.Close()
        AddHandler Preview.PreviewKeyDown,
            Sub(Sender, Args)
                If Args.Key <> Key.Escape Then Return
                Args.Handled = True
                Preview.Close()
            End Sub
        Actions.Children.Add(ClosePreview)
        Dim PreviewCard As New MyCard With {.CornerRadius = New CornerRadius(10), .HasMouseAnimation = False, .UseAnimation = False}
        PreviewCard.Children.Add(New Image With {.Source = Card, .Stretch = Stretch.Uniform, .Margin = New Thickness(10)})
        Layout.Children.Add(PreviewCard)
        Preview.Content = Layout
        Preview.ShowDialog()
    End Sub

    Public Function Render(Code As String, World As MuseumWorld, Cover As BitmapSource, CoverIsIcon As Boolean, GameVersion As String) As BitmapSource
        Const Width As Integer = 1200
        Const Height As Integer = 690
        Dim Invite As LinkInvite = Nothing
        Dim InviteError = LinkInvite.TryParse(Code, Invite)
        If InviteError IsNot Nothing Then Throw New ArgumentException(InviteError, NameOf(Code))
        Code = LinkInvite.Build(Invite.McToken, Invite.ModHash, Invite.Endpoint)
        If Not WorldMuseum.IsEnabled Then
            World = Nothing
            Cover = Nothing
        End If
        Dim Qr = InviteQrCode.Encode(Code)
        Dim Ink = ThemeBrush("ColorBrush1", Color.FromRgb(52, 61, 74))
        Dim Accent = ThemeBrush("ColorBrush2", Color.FromRgb(11, 91, 203))
        Dim Line = ThemeBrush("ColorBrush6", Color.FromRgb(213, 230, 253))
        Dim Surface = ThemeBrush("ColorBrush8", Color.FromRgb(234, 242, 254))
        Dim Caption As Brush = Ink
        Dim Visual As New DrawingVisual()
        Using Canvas = Visual.RenderOpen()
            Canvas.DrawRectangle(Brushes.White, Nothing, New Rect(0, 0, Width, Height))
            Dim PictureBounds As New Rect(32, 32, Width - 64, 306)
            Dim PictureShape As New RectangleGeometry(PictureBounds, 20, 20)
            Canvas.DrawGeometry(Surface, Nothing, PictureShape)
            Canvas.PushClip(PictureShape)
            If Cover IsNot Nothing AndAlso Not CoverIsIcon Then
                Dim Scale As Double = Math.Max(PictureBounds.Width / Cover.PixelWidth, PictureBounds.Height / Cover.PixelHeight)
                Dim CoverWidth = Cover.PixelWidth * Scale
                Dim CoverHeight = Cover.PixelHeight * Scale
                Canvas.DrawImage(Cover, New Rect((Width - CoverWidth) / 2, PictureBounds.Y + (PictureBounds.Height - CoverHeight) / 2, CoverWidth, CoverHeight))
                Canvas.DrawRectangle(New SolidColorBrush(Color.FromArgb(176, 14, 24, 40)), Nothing, PictureBounds)
                Caption = Brushes.White
            ElseIf Cover IsNot Nothing Then
                Canvas.DrawRoundedRectangle(Brushes.White, Nothing, New Rect(930, 68, 198, 198), 12, 12)
                Canvas.DrawImage(Cover, New Rect(939, 77, 180, 180))
            End If
            Canvas.DrawRoundedRectangle(Accent, Nothing, New Rect(72, 83, 58, 34), 7, 7)
            DrawText(Canvas, "PCL", 19, Brushes.White, 82, 87, 52, True)
            DrawText(Canvas, If(World?.Name, "联机邀请"), 54, Caption, 72, 151, 900, True, MaxHeight:=116)
            Dim VersionText = If(String.IsNullOrWhiteSpace(GameVersion), "Minecraft Java 版", "Minecraft Java 版 · " & GameVersion)
            DrawText(Canvas, VersionText, 23, Caption, 74, 257, 820)
            Canvas.Pop()
            Canvas.DrawLine(New Pen(Line, 2), New Point(58, 367), New Point(1142, 367))
            Dim LeftWidth As Integer = If(Qr Is Nothing, 1062, 720)
            DrawText(Canvas, "服务器地址", 17, Accent, 72, 397, LeftWidth, True)
            DrawText(Canvas, Invite.Endpoint, 28, Ink, 72, 426, LeftWidth, UseMono:=True, MaxHeight:=48)
            DrawText(Canvas, "在 PCL 的联机页粘贴邀请码", 19, Accent, 72, 507, LeftWidth, True)
            DrawText(Canvas, Code, 20, Ink, 72, 542, LeftWidth, UseMono:=True, MaxHeight:=112)
            If Qr IsNot Nothing Then
                Const PixelSize As Integer = 4
                Const QuietZone As Integer = 4
                Dim Count = Qr.GetLength(0)
                Dim QrWidth = (Count + QuietZone * 2) * PixelSize
                Dim X = Width - 54 - QrWidth
                Const Y As Integer = 398
                Canvas.DrawRoundedRectangle(Brushes.White, New Pen(Line, 2), New Rect(X - 6, Y - 6, QrWidth + 12, QrWidth + 12), 9, 9)
                For Row = 0 To Count - 1
                    For Col = 0 To Count - 1
                        If Qr(Row, Col) Then Canvas.DrawRectangle(Brushes.Black, Nothing,
                            New Rect(X + (Col + QuietZone) * PixelSize, Y + (Row + QuietZone) * PixelSize, PixelSize, PixelSize))
                    Next
                Next
            End If
        End Using
        Dim Bitmap As New RenderTargetBitmap(Width, Height, 96, 96, PixelFormats.Pbgra32)
        Bitmap.Render(Visual)
        Bitmap.Freeze()
        Return Bitmap
    End Function

    Private Sub DrawText(Canvas As DrawingContext, Value As String, Size As Integer, Ink As Brush,
                         X As Double, Y As Double, Width As Double,
                         Optional Bold As Boolean = False, Optional UseMono As Boolean = False, Optional MaxHeight As Double = 0)
        Dim Typeface As New Typeface(New FontFamily(If(UseMono, "Consolas", "Microsoft YaHei UI, Segoe UI")),
                                     FontStyles.Normal, If(Bold, FontWeights.SemiBold, FontWeights.Normal), FontStretches.Normal)
        Dim Text As New FormattedText(Value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface, Size, Ink, 1) With {
            .MaxTextWidth = Width, .Trimming = TextTrimming.CharacterEllipsis
        }
        If MaxHeight > 0 Then Text.MaxTextHeight = MaxHeight
        Canvas.DrawText(Text, New Point(X, Y))
    End Sub

    Public Sub SavePng(Card As BitmapSource, Target As String)
        Dim Temporary = Path.Combine(Path.GetDirectoryName(Target), ".pcl-postcard-" & Guid.NewGuid().ToString("N") & ".tmp")
        Try
            Dim Encoder As New PngBitmapEncoder
            Encoder.Frames.Add(BitmapFrame.Create(Card))
            Using Output As New FileStream(Temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                Encoder.Save(Output)
            End Using
            If File.Exists(Target) Then File.Replace(Temporary, Target, Nothing, True) Else File.Move(Temporary, Target)
        Finally
            If File.Exists(Temporary) Then File.Delete(Temporary)
        End Try
    End Sub
End Module
