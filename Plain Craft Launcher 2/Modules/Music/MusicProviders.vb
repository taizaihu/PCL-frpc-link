Imports System.Threading

''' <summary>
''' 音源适配层接口。首版只注册酷狗；其他平台保留能力边界，不包含登录或抓取实现。
''' </summary>
Public Interface IMusicProvider
    ReadOnly Property Platform As MusicPlatformKind
    ReadOnly Property DisplayName As String
    ReadOnly Property IsImplemented As Boolean
    ReadOnly Property IsLoggedIn As Boolean
    ReadOnly Property AccountName As String
    ReadOnly Property RiskMessage As String

    Function CreateQr() As MusicQrSession
    Function PollQr(CancellationToken As System.Threading.CancellationToken) As MusicQrPoll
    Function CompleteQrLogin(Poll As MusicQrPoll, CancellationToken As System.Threading.CancellationToken) As Boolean
    Sub Logout()
    Function RenewSessionIfDue(CancellationToken As System.Threading.CancellationToken) As Boolean
    Function RefreshLibrary(CancellationToken As System.Threading.CancellationToken) As MusicLibrarySnapshot
    Function Search(Keyword As String, Page As Integer, CancellationToken As System.Threading.CancellationToken) As MusicSearchPage
    Function ResolveStream(Track As MusicTrack, CancellationToken As System.Threading.CancellationToken) As MusicStreamResolution
End Interface

''' <summary>未来平台只占位；调用时明确返回「尚未实现」，不会访问网络或影响酷狗。</summary>
Public NotInheritable Class MusicPlatformPlaceholder
    Implements IMusicProvider

    Public ReadOnly Property Platform As MusicPlatformKind Implements IMusicProvider.Platform
    Public ReadOnly Property DisplayName As String Implements IMusicProvider.DisplayName
    Public ReadOnly Property IsImplemented As Boolean Implements IMusicProvider.IsImplemented
        Get
            Return False
        End Get
    End Property
    Public ReadOnly Property IsLoggedIn As Boolean Implements IMusicProvider.IsLoggedIn
        Get
            Return False
        End Get
    End Property
    Public ReadOnly Property AccountName As String Implements IMusicProvider.AccountName
        Get
            Return ""
        End Get
    End Property
    Public ReadOnly Property RiskMessage As String Implements IMusicProvider.RiskMessage
        Get
            Return ""
        End Get
    End Property

    Public Sub New(Kind As MusicPlatformKind, Name As String)
        Platform = Kind
        DisplayName = Name
    End Sub

    Private Function NotAvailable() As Exception
        Return New MusicRiskException(MusicAvailability.Unavailable)
    End Function

    Public Function CreateQr() As MusicQrSession Implements IMusicProvider.CreateQr
        Throw NotAvailable()
    End Function
    Public Function PollQr(Token As System.Threading.CancellationToken) As MusicQrPoll Implements IMusicProvider.PollQr
        Throw NotAvailable()
    End Function
    Public Function CompleteQrLogin(Poll As MusicQrPoll, Token As System.Threading.CancellationToken) As Boolean Implements IMusicProvider.CompleteQrLogin
        Throw NotAvailable()
    End Function
    Public Sub Logout() Implements IMusicProvider.Logout
    End Sub
    Public Function RenewSessionIfDue(Token As System.Threading.CancellationToken) As Boolean Implements IMusicProvider.RenewSessionIfDue
        Throw NotAvailable()
    End Function
    Public Function RefreshLibrary(Token As System.Threading.CancellationToken) As MusicLibrarySnapshot Implements IMusicProvider.RefreshLibrary
        Throw NotAvailable()
    End Function
    Public Function Search(Keyword As String, Page As Integer, Token As System.Threading.CancellationToken) As MusicSearchPage Implements IMusicProvider.Search
        Throw NotAvailable()
    End Function
    Public Function ResolveStream(Track As MusicTrack, Token As System.Threading.CancellationToken) As MusicStreamResolution Implements IMusicProvider.ResolveStream
        Throw NotAvailable()
    End Function
End Class

Public Module MusicProviderRegistry
    Public ReadOnly Kugou As New KugouMusicProvider()

    Public Function GetProvider(Kind As MusicPlatformKind) As IMusicProvider
        Select Case Kind
            Case MusicPlatformKind.Kugou : Return Kugou
            Case MusicPlatformKind.Netease : Return New MusicPlatformPlaceholder(MusicPlatformKind.Netease, "网易云音乐")
            Case MusicPlatformKind.QqMusic : Return New MusicPlatformPlaceholder(MusicPlatformKind.QqMusic, "QQ 音乐")
            Case MusicPlatformKind.Soda : Return New MusicPlatformPlaceholder(MusicPlatformKind.Soda, "汽水音乐")
            Case Else : Throw New ArgumentOutOfRangeException(NameOf(Kind))
        End Select
    End Function
End Module
