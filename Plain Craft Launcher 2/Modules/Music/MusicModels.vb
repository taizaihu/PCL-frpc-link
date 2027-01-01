Imports System.Runtime.Serialization

''' <summary>PCL 内嵌音乐播放器使用的平台标识。首版只注册酷狗的实现。</summary>
Public Enum MusicPlatformKind
    Kugou = 1
    Netease = 2
    QqMusic = 3
    Soda = 4
End Enum

Public Enum MusicAvailability
    Unknown = 0
    Playable = 1
    TrialOnly = 2
    NoEntitlement = 3
    RegionRestricted = 4
    FormatUnsupported = 5
    VerificationRequired = 6
    LoginExpired = 7
    NetworkError = 8
    Unavailable = 9
End Enum

Public Enum MusicLoopMode
    List = 0
    One = 1
End Enum

Public Enum MusicPlayerStatus
    Stopped = 0
    Resolving = 1
    Buffering = 2
    Playing = 3
    Paused = 4
    Failed = 5
End Enum

''' <summary>所有音源共享的歌曲模型；展示字段与平台私有字段分开，界面不接触 Cookie 或票据。</summary>
Public Class MusicTrack
    Implements System.ComponentModel.INotifyPropertyChanged

    Public Event PropertyChanged As System.ComponentModel.PropertyChangedEventHandler Implements System.ComponentModel.INotifyPropertyChanged.PropertyChanged

    Public Property Platform As MusicPlatformKind = MusicPlatformKind.Kugou
    ''' <summary>统一稳定 ID：酷狗为 32 位大写音频 hash。</summary>
    Public Property Id As String = ""
    Public Property Title As String = ""
    Public Property Artists As New List(Of String)
    Public Property Album As String = ""
    Public Property CoverUrl As String = ""
    Public Property DurationMs As Long = 0
    ''' <summary>酷狗标准版音频 hash；与 Id 相同，独立保存以便未来平台拥有不同的媒体 ID。</summary>
    Public Property MediaHash As String = ""
    Public Property AlbumId As String = ""
    Public Property AlbumAudioId As String = ""

    Private _Availability As MusicAvailability = MusicAvailability.Unknown
    Public Property Availability As MusicAvailability
        Get
            Return _Availability
        End Get
        Set(value As MusicAvailability)
            If _Availability = value Then Return
            _Availability = value
            RaiseEvent PropertyChanged(Me, New System.ComponentModel.PropertyChangedEventArgs(NameOf(Availability)))
        End Set
    End Property

    Private _StatusText As String = "待取址"
    Public Property StatusText As String
        Get
            Return _StatusText
        End Get
        Set(value As String)
            If _StatusText = value Then Return
            _StatusText = value
            RaiseEvent PropertyChanged(Me, New System.ComponentModel.PropertyChangedEventArgs(NameOf(StatusText)))
        End Set
    End Property

    Public ReadOnly Property ArtistText As String
        Get
            If Artists Is Nothing OrElse Artists.Count = 0 Then Return "未知歌手"
            Return String.Join(" / ", Artists)
        End Get
    End Property

    Public ReadOnly Property Subtitle As String
        Get
            Dim Parts As New List(Of String) From {ArtistText}
            If Not String.IsNullOrWhiteSpace(Album) Then Parts.Add(Album)
            If DurationMs > 0 Then Parts.Add(FormatDuration(DurationMs))
            Return String.Join(" · ", Parts)
        End Get
    End Property

    Public ReadOnly Property StatusLine As String
        Get
            Return If(String.IsNullOrWhiteSpace(StatusText), AvailabilityText(Availability), StatusText)
        End Get
    End Property

    Public Shared Function AvailabilityText(Value As MusicAvailability) As String
        Select Case Value
            Case MusicAvailability.Playable : Return "可播放"
            Case MusicAvailability.TrialOnly : Return "仅试听，已跳过"
            Case MusicAvailability.NoEntitlement : Return "无播放权限或暂无可用地址"
            Case MusicAvailability.RegionRestricted : Return "地区限制"
            Case MusicAvailability.FormatUnsupported : Return "格式不支持，首版只播放标准 MP3"
            Case MusicAvailability.VerificationRequired : Return "需要到酷狗 App 完成验证"
            Case MusicAvailability.LoginExpired : Return "登录已失效，请重新扫码"
            Case MusicAvailability.NetworkError : Return "网络错误，请稍后重试"
            Case MusicAvailability.Unavailable : Return "暂无可用播放地址"
            Case Else : Return "待取址"
        End Select
    End Function

    Public Shared Function FormatDuration(Milliseconds As Long) As String
        If Milliseconds < 0 Then Milliseconds = 0
        Dim TotalSeconds As Long = Milliseconds \ 1000
        Return $"{TotalSeconds \ 60:00}:{TotalSeconds Mod 60:00}"
    End Function

    Public Function CloneForQueue() As MusicTrack
        Return New MusicTrack With {
            .Platform = Platform, .Id = Id, .Title = Title, .Artists = New List(Of String)(Artists),
            .Album = Album, .CoverUrl = CoverUrl, .DurationMs = DurationMs, .MediaHash = MediaHash,
            .AlbumId = AlbumId, .AlbumAudioId = AlbumAudioId,
            .Availability = Availability, .StatusText = StatusText
        }
    End Function
End Class

Public Class MusicPlaylist
    Public Property Id As String = ""
    Public Property NativeId As Long = 0
    Public Property Name As String = ""
    Public Property OwnerId As String = ""
    Public Property CoverUrl As String = ""
    Public Property TrackCount As Integer = 0
    Public Property IsLiked As Boolean = False
    Public Property IsOwned As Boolean = False
    Public Property IsCollected As Boolean = False
    Public Property Kind As String = "playlist"

    Public ReadOnly Property DisplayName As String
        Get
            If IsLiked Then Return "我喜欢 · " & Name
            If IsCollected Then Return "收藏 · " & Name
            Return Name
        End Get
    End Property
End Class

Public Class MusicSearchPage
    Public Property Query As String = ""
    Public Property Page As Integer = 1
    Public Property Tracks As New List(Of MusicTrack)
    Public Property HasMore As Boolean = False
    Public Property Total As Integer = 0
End Class

Public Class MusicLibrarySnapshot
    Public Property Platform As MusicPlatformKind = MusicPlatformKind.Kugou
    Public Property AccountId As String = ""
    Public Property UpdatedAtUtc As DateTime = DateTime.UtcNow
    Public Property Playlists As New List(Of MusicPlaylist)
    Public Property TracksByPlaylist As New Dictionary(Of String, List(Of MusicTrack))(StringComparer.Ordinal)
End Class

''' <summary>取址结果：地址只在内存/短暂播放流程中存在，不写入日志或持久缓存。</summary>
Public Class MusicStreamResolution
    Public Property TrackId As String = ""
    Public Property Availability As MusicAvailability = MusicAvailability.Unavailable
    Public Property StatusText As String = ""
    Public Property StreamUrl As String = ""
    Public Property Format As String = ""
    Public Property IsTrial As Boolean = False
    Public Property ErrorCode As Long = 0
End Class

Public Class MusicQrSession
    Public Property Key As String = ""
    Public Property ImagePng As Byte() = Nothing
    Public Property ExpiresAtUtc As DateTime = DateTime.UtcNow.AddMinutes(3)
End Class

Public Class MusicQrPoll
    Public Property State As String = "waiting"
    Public Property UserId As String = ""
    Public Property QrToken As String = ""
    Public Property Nickname As String = ""
    Public Property AvatarUrl As String = ""
End Class

Public Class MusicRiskException
    Inherits Exception

    Public ReadOnly Property Kind As MusicAvailability
    Public ReadOnly Property PlatformCode As Long
    Public ReadOnly Property UserMessage As String

    Public Sub New(kind As MusicAvailability, Optional platformCode As Long = 0, Optional userMessage As String = "")
        MyBase.New(If(String.IsNullOrWhiteSpace(userMessage), MusicTrack.AvailabilityText(kind), userMessage))
        Me.Kind = kind
        Me.PlatformCode = platformCode
        Me.UserMessage = If(String.IsNullOrWhiteSpace(userMessage), MusicTrack.AvailabilityText(kind), userMessage)
    End Sub
End Class

''' <summary>日志白名单：只输出平台、操作、结果和数字状态，不接收地址、报文、Cookie、令牌或账号。</summary>
Public Module MusicLog
    Public Sub Info(Operation As String, Outcome As String, Optional Code As Long = 0)
        Try
            Logger.Info($"酷狗音乐 [{Safe(Operation)}] {Safe(Outcome)} code={Code}")
        Catch
        End Try
    End Sub

    Public Sub Warn(Operation As String, Outcome As String, Optional Code As Long = 0)
        Try
            Logger.Warn($"酷狗音乐 [{Safe(Operation)}] {Safe(Outcome)} code={Code}")
        Catch
        End Try
    End Sub

    Private Function Safe(Value As String) As String
        If String.IsNullOrEmpty(Value) Then Return ""
        Dim Builder As New Text.StringBuilder(Value.Length)
        For Each Ch As Char In Value
            If (Ch >= "a"c AndAlso Ch <= "z"c) OrElse (Ch >= "A"c AndAlso Ch <= "Z"c) OrElse (Ch >= "0"c AndAlso Ch <= "9"c) OrElse Ch = "_"c OrElse Ch = "-"c Then Builder.Append(Ch)
        Next
        Return Builder.ToString()
    End Function
End Module
