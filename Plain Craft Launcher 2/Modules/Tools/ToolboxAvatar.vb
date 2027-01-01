Imports System.IO
Imports System.Windows.Media.Imaging

''' <summary>
''' 皮肤头像生成器：按 64×64 皮肤布局裁出脸部与帽子层，输出透明背景的像素头像。
''' 不依赖 Avalonia 或 .NET 10 的图像 API。
''' </summary>
Public NotInheritable Class ToolboxAvatar

    Private Const FaceX As Integer = 8
    Private Const FaceY As Integer = 8
    Private Const HatX As Integer = 40
    Private Const HatY As Integer = 8
    Private Const LayerPixels As Integer = 8

    Private Sub New()
    End Sub

    Public Shared Function LoadSkin(FilePath As String) As BitmapSource
        If String.IsNullOrWhiteSpace(FilePath) OrElse Not File.Exists(FilePath) Then
            Throw New InvalidDataException("找不到所选的皮肤文件。")
        End If
        Try
            Using Stream As IO.Stream = File.OpenRead(FilePath)
                Dim Decoder As New PngBitmapDecoder(Stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad)
                If Decoder.Frames.Count = 0 Then Throw New InvalidDataException("图片没有可用的图像帧。")
                Dim Frame As BitmapSource = Decoder.Frames(0)
                If Not IsSupportedSkinSize(Frame.PixelWidth, Frame.PixelHeight) Then
                    Throw New InvalidDataException("图片的大小不正确！请选择 64×64、128×128 等正方形 PNG 皮肤，或旧的 32×32 皮肤。")
                End If
                Dim Converted As New FormatConvertedBitmap(Frame, PixelFormats.Bgra32, Nothing, 0)
                Converted.Freeze()
                Return Converted
            End Using
        Catch ex As InvalidDataException
            Throw
        Catch ex As Exception
            Throw New InvalidDataException("图片解码失败，请选择有效的 PNG 皮肤文件。", ex)
        End Try
    End Function

    ''' <summary>
    ''' 生成 64、96 或 128 像素的头像。旧版 32×32 皮肤只绘制脸部，不叠加帽子层。
    ''' </summary>
    Public Shared Function CreateHead(Skin As BitmapSource, Size As Integer) As BitmapSource
        If Skin Is Nothing Then Throw New ArgumentNullException(NameOf(Skin))
        If Size <= 0 Then Throw New ArgumentOutOfRangeException(NameOf(Size))
        If Not IsSupportedSkinSize(Skin.PixelWidth, Skin.PixelHeight) Then
            Throw New InvalidDataException("图片的大小不正确！请选择有效的 Minecraft 皮肤。")
        End If

        Dim Source As BitmapSource = Skin
        If Source.Format <> PixelFormats.Bgra32 Then
            Dim Converted As New FormatConvertedBitmap(Source, PixelFormats.Bgra32, Nothing, 0)
            Source = Converted
        End If
        Dim Width As Integer = Source.PixelWidth
        Dim Scale As Integer = Math.Max(1, Width \ 64)
        ' 按皮肤的实际像素读取，随后用整数取样放大，保证边缘锐利、没有插值颜色。
        Dim SourceStride As Integer = Width * 4
        Dim SourcePixels(Source.PixelHeight * SourceStride - 1) As Byte
        Source.CopyPixels(SourcePixels, SourceStride, 0)

        Dim OutputStride As Integer = Size * 4
        Dim Output(Size * OutputStride - 1) As Byte
        Dim Margin As Integer = Size \ 16
        Dim Inner As Integer = Size - Size \ 8
        Dim HasHat As Boolean = Width >= 64 AndAlso Source.PixelHeight >= 32

        ' 脸部绘制在内缩区域中，和 CE 的 64×64 头像留边一致。
        For Y As Integer = 0 To Inner - 1
            Dim Sy As Integer = (FaceY * Scale) + Y * LayerPixels * Scale \ Inner
            For X As Integer = 0 To Inner - 1
                Dim Sx As Integer = (FaceX * Scale) + X * LayerPixels * Scale \ Inner
                CopyPixel(SourcePixels, SourceStride, Sx, Sy, Output, OutputStride, X + Margin, Y + Margin, False)
            Next
        Next

        If HasHat Then
            For Y As Integer = 0 To Size - 1
                Dim Sy As Integer = (HatY * Scale) + Y * LayerPixels * Scale \ Size
                For X As Integer = 0 To Size - 1
                    Dim Sx As Integer = (HatX * Scale) + X * LayerPixels * Scale \ Size
                    CopyPixel(SourcePixels, SourceStride, Sx, Sy, Output, OutputStride, X, Y, True)
                Next
            Next
        End If

        Dim Result As BitmapSource = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Bgra32, Nothing, Output, OutputStride)
        Result.Freeze()
        Return Result
    End Function

    Private Shared Sub CopyPixel(Source() As Byte, SourceStride As Integer, Sx As Integer, Sy As Integer,
                                 Destination() As Byte, DestinationStride As Integer, Dx As Integer, Dy As Integer,
                                 Blend As Boolean)
        Dim Si As Integer = Sy * SourceStride + Sx * 4
        Dim Di As Integer = Dy * DestinationStride + Dx * 4
        Dim A As Integer = Source(Si + 3)
        If A = 0 Then Return
        If Not Blend OrElse A = 255 OrElse Destination(Di + 3) = 0 Then
            Destination(Di) = Source(Si)
            Destination(Di + 1) = Source(Si + 1)
            Destination(Di + 2) = Source(Si + 2)
            Destination(Di + 3) = CByte(A)
            Return
        End If
        ' Bgra32 是直通 alpha；将帽子层按 alpha 叠在脸和透明边距上。
        Dim Da As Integer = Destination(Di + 3)
        Dim OutA As Integer = A + Da * (255 - A) \ 255
        If OutA = 0 Then Return
        For Channel As Integer = 0 To 2
            Destination(Di + Channel) = CByte((Source(Si + Channel) * A + Destination(Di + Channel) * Da * (255 - A) \ 255) \ OutA)
        Next
        Destination(Di + 3) = CByte(OutA)
    End Sub

    Private Shared Function IsSupportedSkinSize(Width As Integer, Height As Integer) As Boolean
        If Width <> Height Then Return False
        Return Width = 32 OrElse (Width >= 64 AndAlso Width Mod 64 = 0)
    End Function

    Public Shared Sub SavePng(Image As BitmapSource, FilePath As String)
        If Image Is Nothing Then Throw New ArgumentNullException(NameOf(Image))
        If String.IsNullOrWhiteSpace(FilePath) Then Throw New ArgumentException("保存路径为空。", NameOf(FilePath))
        Dim DirectoryPath As String = Path.GetDirectoryName(Path.GetFullPath(FilePath))
        If Not String.IsNullOrEmpty(DirectoryPath) Then Directory.CreateDirectory(DirectoryPath)
        Dim TempPath As String = FilePath & ".pclpart"
        Try
            Using Stream As IO.Stream = New FileStream(TempPath, FileMode.Create, FileAccess.Write, FileShare.None)
                Dim Encoder As New PngBitmapEncoder()
                Encoder.Frames.Add(BitmapFrame.Create(Image))
                Encoder.Save(Stream)
            End Using
            If File.Exists(FilePath) Then
                File.Replace(TempPath, FilePath, Nothing)
            Else
                File.Move(TempPath, FilePath)
            End If
        Finally
            Try
                If File.Exists(TempPath) Then File.Delete(TempPath)
            Catch
            End Try
        End Try
    End Sub

End Class
