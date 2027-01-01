Imports System.IO
Imports System.Text
Imports System.Windows.Media.Imaging
Imports Newtonsoft.Json.Linq
Imports PCLCS.Minecraft

Public NotInheritable Class MuseumWorld
    Public ReadOnly Property Folder As String
    Public ReadOnly Property Name As String
    Public ReadOnly Property Version As String
    Public ReadOnly Property LastPlayed As DateTimeOffset
    Public ReadOnly Property FromWorldData As Boolean

    Public Sub New(Folder As String, Metadata As WorldSaveMetadata, FileDate As DateTimeOffset)
        Me.Folder = Folder
        Name = If(String.IsNullOrWhiteSpace(Metadata?.Name), Path.GetFileName(Folder), Metadata.Name)
        Version = If(Metadata?.Version, "")
        FromWorldData = Metadata IsNot Nothing AndAlso Metadata.LastPlayed.HasValue
        LastPlayed = If(FromWorldData, Metadata.LastPlayed.Value, FileDate)
    End Sub

    Public ReadOnly Property DateLabel As String
        Get
            Return If(FromWorldData, "上次游玩 ", "存档修改 ") & LastPlayed.ToLocalTime().ToString("yyyy.MM.dd")
        End Get
    End Property
End Class

Public NotInheritable Class MuseumPhoto
    Public ReadOnly Property FilePath As String
    Public ReadOnly Property Thumbnail As BitmapSource

    Public Sub New(FilePath As String, Thumbnail As BitmapSource)
        Me.FilePath = FilePath
        Me.Thumbnail = Thumbnail
    End Sub
End Class

Public Module WorldMuseum
    Public ReadOnly Property IsEnabled As Boolean
        Get
            Return False
        End Get
    End Property

    Private ReadOnly SettingsLock As New Object
    Private ReadOnly Property SettingsPath As String
        Get
            Return Path.Combine(Paths.Base, "PCL", "WorldMuseum.json")
        End Get
    End Property

    Public Function Scan(GamePath As String) As List(Of MuseumWorld)
        Dim Saves = Path.Combine(GamePath, "saves")
        If Not Directory.Exists(Saves) Then Return New List(Of MuseumWorld)
        Return Directory.EnumerateDirectories(Saves).
            Select(AddressOf ReadWorld).
            Where(Function(World) World IsNot Nothing).
            OrderByDescending(Function(World) World.LastPlayed).
            ThenBy(Function(World) World.Name, StringComparer.CurrentCultureIgnoreCase).
            ToList()
    End Function

    Private Function ReadWorld(Folder As String) As MuseumWorld
        Dim Modified As DateTimeOffset? = Nothing
        For Each FileName In {"level.dat", "level.dat_old"}
            Dim FilePath = Path.Combine(Folder, FileName)
            If Not File.Exists(FilePath) Then Continue For
            Modified = If(Modified, New DateTimeOffset(File.GetLastWriteTimeUtc(FilePath)))
            Try
                Return New MuseumWorld(Folder, WorldSaveMetadata.Read(FilePath), Modified.Value)
            Catch ex As InvalidDataException
            Catch ex As IOException
            Catch ex As UnauthorizedAccessException
            End Try
        Next
        Return If(Modified.HasValue, New MuseumWorld(Folder, Nothing, Modified.GetValueOrDefault()), Nothing)
    End Function

    Public Function GetPinnedWorld() As MuseumWorld
        Dim Folder As String
        SyncLock SettingsLock
            Folder = ReadSettings().Value(Of String)("pinned")
        End SyncLock
        If String.IsNullOrWhiteSpace(Folder) OrElse Not Directory.Exists(Folder) Then Return Nothing
        Return ReadWorld(Folder)
    End Function

    Public Sub Pin(World As MuseumWorld)
        SyncLock SettingsLock
            Dim Settings = ReadSettings()
            Settings("pinned") = If(World?.Folder, "")
            SaveSettings(Settings)
        End SyncLock
    End Sub

    Public Function IsPinned(World As MuseumWorld) As Boolean
        SyncLock SettingsLock
            Return String.Equals(ReadSettings().Value(Of String)("pinned"), World.Folder, StringComparison.OrdinalIgnoreCase)
        End SyncLock
    End Function

    Public Function Album(World As MuseumWorld) As List(Of MuseumPhoto)
        Dim Paths As String()
        SyncLock SettingsLock
            Dim Entries = TryCast(WorldEntry(ReadSettings(), World)?("photos"), JArray)
            Paths = If(Entries?.Values(Of String)().Take(24).ToArray(), Array.Empty(Of String)())
        End SyncLock
        Dim Result As New List(Of MuseumPhoto)
        For Each Photo In Paths
            Dim Preview = LoadImage(Photo, 160)
            If Preview IsNot Nothing Then Result.Add(New MuseumPhoto(Photo, Preview))
        Next
        Return Result
    End Function

    Public Sub AddPhotos(World As MuseumWorld, Photos As IEnumerable(Of String))
        SyncLock SettingsLock
            Dim Settings = ReadSettings()
            Dim Entry = WorldEntry(Settings, World, True)
            Dim Previous = TryCast(Entry("photos"), JArray)
            Dim AllPhotos = Photos.Concat(If(Previous?.Values(Of String)(), Enumerable.Empty(Of String)())).
                Where(Function(Photo) File.Exists(Photo)).
                Distinct(StringComparer.OrdinalIgnoreCase).Take(24).ToArray()
            Entry("photos") = JArray.FromObject(AllPhotos)
            If String.IsNullOrWhiteSpace(Entry.Value(Of String)("cover")) AndAlso AllPhotos.Length > 0 Then Entry("cover") = AllPhotos(0)
            SaveSettings(Settings)
        End SyncLock
    End Sub

    Public Sub SetCover(World As MuseumWorld, Photo As MuseumPhoto)
        SyncLock SettingsLock
            Dim Settings = ReadSettings()
            WorldEntry(Settings, World, True)("cover") = Photo.FilePath
            SaveSettings(Settings)
        End SyncLock
    End Sub

    Public Function LoadCover(World As MuseumWorld, Size As Integer, Optional ByRef IsIcon As Boolean = False) As BitmapSource
        IsIcon = False
        If World Is Nothing Then Return Nothing
        Dim Cover As String
        SyncLock SettingsLock
            Cover = WorldEntry(ReadSettings(), World)?.Value(Of String)("cover")
        End SyncLock
        Dim Picture = LoadImage(Cover, Size)
        If Picture IsNot Nothing Then Return Picture
        IsIcon = True
        Return LoadImage(Path.Combine(World.Folder, "icon.png"), 128)
    End Function

    Public Function LoadImage(FilePath As String, MaxSide As Integer) As BitmapSource
        If String.IsNullOrWhiteSpace(FilePath) OrElse Not File.Exists(FilePath) Then Return Nothing
        Try
            Select Case Path.GetExtension(FilePath).ToLowerInvariant()
                Case ".png", ".jpg", ".jpeg"
                Case Else : Return Nothing
            End Select
            Using Stream As New FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                If Stream.Length > 32L * 1024 * 1024 Then Return Nothing
                Dim Frame = BitmapDecoder.Create(Stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand).Frames(0)
                If Frame.PixelWidth <= 0 OrElse Frame.PixelHeight <= 0 OrElse CLng(Frame.PixelWidth) * Frame.PixelHeight > 64000000L Then Return Nothing
                Dim Landscape = Frame.PixelWidth >= Frame.PixelHeight
                Dim DecodeSize = Math.Min(MaxSide, Math.Max(Frame.PixelWidth, Frame.PixelHeight))
                Stream.Position = 0
                Dim Bitmap As New BitmapImage
                Bitmap.BeginInit()
                Bitmap.CacheOption = BitmapCacheOption.OnLoad
                Bitmap.StreamSource = Stream
                If Landscape Then Bitmap.DecodePixelWidth = DecodeSize Else Bitmap.DecodePixelHeight = DecodeSize
                Bitmap.EndInit()
                Bitmap.Freeze()
                Return Bitmap
            End Using
        Catch ex As IOException
        Catch ex As UnauthorizedAccessException
        Catch ex As NotSupportedException
        Catch ex As ArgumentException
        Catch ex As System.IO.FileFormatException
        Catch ex As System.Runtime.InteropServices.COMException
        End Try
        Return Nothing
    End Function

    Public Function MakeStamp(Identity As String) As DrawingImage
        Dim State As Integer = 13
        For Each Character In If(Identity, "")
            State = (State * 127 + Convert.ToInt32(Character)) Mod 1048573
        Next
        Dim Tones = {"#407E6D", "#855746", "#56658F", "#4D7386", "#826324"}
        Dim Ink As New SolidColorBrush(CType(ColorConverter.ConvertFromString(Tones(State Mod Tones.Length)), Color))
        Dim Paper As New SolidColorBrush(Color.FromRgb(250, 242, 218))
        Dim Drawing As New DrawingGroup
        Using Canvas = Drawing.Open()
            Canvas.DrawRoundedRectangle(Paper, Nothing, New Rect(0, 0, 48, 48), 8, 8)
            For Row = 0 To 4
                For Col = 0 To 2
                    State = (State * 89 + 13) Mod 1048573
                    If State Mod 3 = 0 AndAlso (Row <> 2 OrElse Col <> 2) Then Continue For
                    Canvas.DrawRectangle(Ink, Nothing, New Rect(7 + 7 * Col, 7 + 7 * Row, 6, 6))
                    If Col <> 2 Then Canvas.DrawRectangle(Ink, Nothing, New Rect(7 + 7 * (4 - Col), 7 + 7 * Row, 6, 6))
                Next
            Next
        End Using
        Dim Image As New DrawingImage(Drawing)
        Image.Freeze()
        Return Image
    End Function

    Private Function WorldEntry(Settings As JObject, World As MuseumWorld, Optional Create As Boolean = False) As JObject
        Dim Worlds = TryCast(Settings("worlds"), JObject)
        If Worlds Is Nothing Then
            If Not Create Then Return Nothing
            Worlds = New JObject()
            Settings("worlds") = Worlds
        End If
        Dim Key = Path.GetFullPath(World.Folder).ToUpperInvariant()
        Dim Entry = TryCast(Worlds(Key), JObject)
        If Entry Is Nothing AndAlso Create Then
            Entry = New JObject()
            Worlds(Key) = Entry
        End If
        Return Entry
    End Function

    Private Function ReadSettings() As JObject
        If Not File.Exists(SettingsPath) Then Return New JObject
        Return JObject.Parse(File.ReadAllText(SettingsPath, Encoding.UTF8))
    End Function

    Private Sub SaveSettings(Settings As JObject)
        Dim Target = SettingsPath
        Directory.CreateDirectory(Path.GetDirectoryName(Target))
        Dim Temporary = Target & "." & Guid.NewGuid().ToString("N") & ".tmp"
        Try
            File.WriteAllText(Temporary, Settings.ToString(), New UTF8Encoding(False))
            If File.Exists(Target) Then File.Replace(Temporary, Target, Nothing, True) Else File.Move(Temporary, Target)
        Finally
            If File.Exists(Temporary) Then File.Delete(Temporary)
        End Try
    End Sub
End Module
