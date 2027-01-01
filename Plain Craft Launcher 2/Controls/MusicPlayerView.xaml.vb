Imports System.Windows.Threading

''' <summary>
''' PCL 内嵌酷狗音乐页面。只使用 MyCard、MyButton、MyTextBox、MyComboBox、MySlider、MyHint 等 PCL 控件；
''' 所有网络、缓存与编码在后台线程，播放状态来自应用级 MusicPlayerService。
''' </summary>
Public Class MusicPlayerView
    Public Event CloseRequested As Action

    Private ReadOnly Player As MusicPlayerService = MusicPlayer.Service
    Private ReadOnly Provider As IMusicProvider = MusicPlayer.Service.Provider
    Private ReadOnly UiTimer As DispatcherTimer

    Private _loginVersion As Integer = 0
    Private _loginCts As CancellationTokenSource = Nothing
    Private _searchVersion As Integer = 0
    Private _searchCts As CancellationTokenSource = Nothing
    Private _libraryVersion As Integer = 0
    Private _libraryCts As CancellationTokenSource = Nothing
    Private _library As MusicLibrarySnapshot = Nothing
    Private _libraryVisible As Integer = 100
    Private _searchTracks As New List(Of MusicTrack)
    Private _searchQuery As String = ""
    Private _searchPage As Integer = 0
    Private _searchMore As Boolean = False
    Private _updatingPlaylists As Boolean = False
    Private _updatingProgress As Boolean = False
    Private _updatingVolume As Boolean = False
    Private _lastUserProgressTick As Integer = 0
    Private _lastUserVolumeTick As Integer = 0
    Private ReadOnly _searchStatusBlocks As New Dictionary(Of TextBlock, MusicTrack)
    Private ReadOnly _libraryStatusBlocks As New Dictionary(Of TextBlock, MusicTrack)
    Private _activatedOnce As Boolean = False

    Public Sub New()
        InitializeComponent()
        UiTimer = New DispatcherTimer With {.Interval = TimeSpan.FromMilliseconds(250)}
        AddHandler UiTimer.Tick, AddressOf UiTimer_Tick
        AddHandler Player.Changed, AddressOf Player_Changed
        AddHandler Loaded, AddressOf View_Loaded
        AddHandler Unloaded, AddressOf View_Unloaded
        SldVolume.Value = Player.Volume
        LabVolume.Text = Player.Volume.ToString() & "%"
        RefreshPlaybackUi()
    End Sub

    Private Sub View_Loaded(sender As Object, e As RoutedEventArgs)
        UiTimer.Start()
    End Sub

    Private Sub View_Unloaded(sender As Object, e As RoutedEventArgs)
        UiTimer.Stop()
    End Sub

    ''' <summary>宿主页面打开覆盖层时调用；只在用户明确打开音乐时进行会话检查，不随 PCL 启动联网。</summary>
    Public Sub ActivateView()
        _activatedOnce = True
        UiTimer.Start()
        RefreshAccountUi()
        RefreshPlaybackUi()
        RefreshTrackTexts()
        If Not Provider.IsLoggedIn Then
            ShowAccountLibraryEmpty("尚未登录。点击「扫码登录并播放」后会用酷狗 App 确认，不会在 PCL 启动时自动联网。")
            Return
        End If
        If _library Is Nothing Then _library = MusicSessionStore.LoadLibrary()
        If _library IsNot Nothing AndAlso _library.Platform = MusicPlatformKind.Kugou AndAlso _library.AccountId.Length > 0 Then
            ApplyLibraryToUi(_library, False)
        Else
            _library = Nothing
            ShowAccountLibraryEmpty("已恢复酷狗登录，正在读取账号歌单…")
            RefreshLibraryAsync(False)
        End If
        RunQuietSessionRenew()
        If _library IsNot Nothing AndAlso DateTime.UtcNow - _library.UpdatedAtUtc > TimeSpan.FromMinutes(15) Then
            RefreshLibraryAsync(False)
        End If
    End Sub

    Public Sub DeactivateView()
        CancelQrLogin(False)
    End Sub

    Private Sub BtnBack_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnBack.Click
        CancelQrLogin(False)
        RaiseEvent CloseRequested()
    End Sub

    '=====================================================================
    ' 线程切换与统一错误展示
    '=====================================================================

    Private Sub Post(Action As Action)
        If Dispatcher.CheckAccess Then
            Action()
        Else
            Dispatcher.BeginInvoke(Action)
        End If
    End Sub

    Private Sub ShowHint(Text As String, Optional Theme As MyHint.Themes = MyHint.Themes.Blue)
        If String.IsNullOrWhiteSpace(Text) Then
            Post(Sub() HintMain.Visibility = Visibility.Collapsed)
            Return
        End If
        Post(
            Sub()
                HintMain.Theme = Theme
                HintMain.Text = Text
                HintMain.Visibility = Visibility.Visible
            End Sub)
    End Sub

    Private Sub PostQr(Version As Integer, Callback As Action)
        Post(
            Sub()
                If Version = _loginVersion Then Callback()
            End Sub)
    End Sub

    Private Sub HandleUiFailure(ex As Exception, Fallback As String)
        If TypeOf ex Is OperationCanceledException Then Return
        If TypeOf ex Is MusicRiskException Then
            Dim Risk As MusicRiskException = CType(ex, MusicRiskException)
            Dim Text As String = If(Risk.Kind = MusicAvailability.VerificationRequired AndAlso Not String.IsNullOrWhiteSpace(Provider.RiskMessage), Provider.RiskMessage, Risk.UserMessage)
            ShowHint(Text, MyHint.Themes.Yellow)
            If Risk.Kind = MusicAvailability.LoginExpired Then RefreshAccountUi()
        Else
            MusicLog.Warn("music-ui", "operation-failed")
            ShowHint(Fallback, MyHint.Themes.Yellow)
        End If
    End Sub

    '=====================================================================
    ' 账号：仅二维码登录、自动读取一次、显式退出
    '=====================================================================

    Private Sub RefreshAccountUi()
        Post(
            Sub()
                Dim Logged As Boolean = Provider.IsLoggedIn
                LabAccountName.Text = If(Logged, Provider.AccountName, "未登录")
                BtnLogin.Visibility = If(Logged, Visibility.Collapsed, Visibility.Visible)
                BtnLogout.Visibility = If(Logged, Visibility.Visible, Visibility.Collapsed)
                If Logged Then
                    PanQr.Visibility = Visibility.Collapsed
                    LabAccountHint.Text = "登录会话已加密保存在本机。关闭 PCL 不会丢失账号；退出登录会清除会话和账号歌单缓存。"
                Else
                    LabAccountHint.Text = "支持酷狗音乐普通版 App 扫码。其他平台当前只保留适配接口，不在首版界面开放。"
                End If
            End Sub)
    End Sub

    Private Sub ShowAccountLibraryEmpty(Text As String)
        LabLibraryStatus.Text = Text
        CmbPlaylists.ItemsSource = Nothing
        PanLibraryResults.Children.Clear()
        _libraryStatusBlocks.Clear()
        BtnLibraryMore.Visibility = Visibility.Collapsed
    End Sub

    Private Sub BtnLogin_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnLogin.Click
        BeginQrLogin()
    End Sub

    Private Sub BtnQrRefresh_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnQrRefresh.Click
        BeginQrLogin()
    End Sub

    Private Sub BeginQrLogin()
        _loginVersion += 1
        Dim Version As Integer = _loginVersion
        CancelQrLogin(False)
        _loginCts = New CancellationTokenSource()
        Dim Token As CancellationToken = _loginCts.Token
        BtnLogin.IsEnabled = False
        BtnQrRefresh.IsEnabled = False
        PanQr.Visibility = Visibility.Visible
        ImgQr.Source = Nothing
        LabQrStatus.Text = "正在获取登录二维码…"
        HintMain.Visibility = Visibility.Collapsed
        Task.Run(
            Sub()
                Try
                    Dim Qr As MusicQrSession = Provider.CreateQr()
                    Token.ThrowIfCancellationRequested()
                    Dim Bitmap As BitmapImage = LoadBitmap(Qr.ImagePng)
                    Post(
                        Sub()
                            If Version <> _loginVersion Then Return
                            ImgQr.Source = Bitmap
                            LabQrStatus.Text = "等待使用酷狗音乐 App 扫码…"
                            BtnQrRefresh.IsEnabled = True
                        End Sub)
                    Do While Not Token.IsCancellationRequested
                        If DateTime.UtcNow >= Qr.ExpiresAtUtc Then
                            PostQr(Version, Sub() FinishQrUi("二维码已过期。需要重新登录时点击「重新获取二维码」，不会自动刷新。"))
                            Return
                        End If
                        Thread.Sleep(2000)
                        Token.ThrowIfCancellationRequested()
                        Dim Poll As MusicQrPoll = Provider.PollQr(Token)
                        If Poll.State = "scanned" Then
                            PostQr(Version, Sub() LabQrStatus.Text = "已扫码，请在手机酷狗音乐 App 中确认登录。")
                        ElseIf Poll.State = "waiting" Then
                            PostQr(Version, Sub() LabQrStatus.Text = "等待使用酷狗音乐 App 扫码…")
                        ElseIf Poll.State = "expired" Then
                            PostQr(Version, Sub() FinishQrUi("二维码已失效。点击「重新获取二维码」手动开始新的登录。"))
                            Return
                        ElseIf Poll.State = "confirmed" Then
                            PostQr(Version, Sub() LabQrStatus.Text = "手机已确认，正在建立加密会话…")
                            Provider.CompleteQrLogin(Poll, Token)
                            PostQr(Version, Sub() FinishLoginUi())
                            Return
                        End If
                    Loop
                Catch ex As OperationCanceledException
                Catch ex As MusicRiskException
                    Post(
                        Sub()
                            If Version <> _loginVersion Then Return
                            FinishQrUi(If(Not String.IsNullOrWhiteSpace(Provider.RiskMessage), Provider.RiskMessage, ex.UserMessage))
                            ShowHint(If(Not String.IsNullOrWhiteSpace(Provider.RiskMessage), Provider.RiskMessage, ex.UserMessage), MyHint.Themes.Yellow)
                        End Sub)
                Catch ex As Exception
                    Post(
                        Sub()
                            If Version <> _loginVersion Then Return
                            FinishQrUi("登录流程已停止。请稍后由你手动重新获取二维码。")
                            HandleUiFailure(ex, "登录流程暂时失败，请稍后手动重试。")
                        End Sub)
                End Try
            End Sub)
    End Sub

    Private Shared Function LoadBitmap(Bytes As Byte()) As BitmapImage
        Using Stream As New MemoryStream(Bytes)
            Dim Image As New BitmapImage()
            Image.BeginInit()
            Image.CacheOption = BitmapCacheOption.OnLoad
            Image.StreamSource = Stream
            Image.EndInit()
            Image.Freeze()
            Return Image
        End Using
    End Function

    Private Sub FinishQrUi(Message As String)
        LabQrStatus.Text = Message
        BtnLogin.IsEnabled = True
        BtnQrRefresh.IsEnabled = True
    End Sub

    Private Sub FinishLoginUi()
        BtnLogin.IsEnabled = True
        BtnQrRefresh.IsEnabled = True
        PanQr.Visibility = Visibility.Collapsed
        _library = Nothing
        RefreshAccountUi()
        LabLibraryStatus.Text = "登录成功，正在读取「我喜欢」和收藏歌单…"
        ShowHint("已安全登录酷狗音乐。正在读取你的账号歌单，默认从「我喜欢」的第一首可播放歌曲开始列表循环。", MyHint.Themes.Blue)
        RefreshLibraryAsync(True)
    End Sub

    Private Sub CancelQrLogin(Optional UpdateButton As Boolean = True)
        If _loginCts IsNot Nothing Then
            Try : _loginCts.Cancel() : Catch : End Try
            _loginCts = Nothing
        End If
        If UpdateButton Then FinishQrUi("已取消等待。需要登录时请手动重新获取二维码。")
    End Sub

    Private Sub BtnLogout_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnLogout.Click
        _loginVersion += 1
        CancelQrLogin(False)
        _libraryVersion += 1
        If _libraryCts IsNot Nothing Then Try : _libraryCts.Cancel() : Catch : End Try
        Player.ResetAfterLogout()
        Provider.Logout()
        _library = Nothing
        _libraryStatusBlocks.Clear()
        PanQr.Visibility = Visibility.Collapsed
        RefreshAccountUi()
        RefreshPlaybackUi()
        ShowAccountLibraryEmpty("已退出登录。加密会话与账号歌单缓存已从本机清除；搜索仍可使用，播放需要再次扫码登录。")
        ShowHint("已退出酷狗音乐，播放和账号歌单缓存已清除。", MyHint.Themes.Blue)
    End Sub

    Private Sub RunQuietSessionRenew()
        If Not Provider.IsLoggedIn Then Return
        Dim AccountVersion As Integer = _loginVersion
        Task.Run(
            Sub()
                Try
                    Dim Renewed As Boolean = Provider.RenewSessionIfDue(CancellationToken.None)
                    If Renewed Then ShowHint("酷狗登录会话已续期并重新加密保存。", MyHint.Themes.Blue)
                Catch ex As MusicRiskException
                    If ex.Kind = MusicAvailability.LoginExpired Then
                        Post(Sub() RefreshAccountUi())
                    End If
                    If ex.Kind <> MusicAvailability.NetworkError Then ShowHint(If(Not String.IsNullOrWhiteSpace(Provider.RiskMessage), Provider.RiskMessage, ex.UserMessage), MyHint.Themes.Yellow)
                Catch
                    MusicLog.Warn("session-renew", "ui-deferred")
                End Try
            End Sub)
    End Sub

    '=====================================================================
    ' 账号歌单 + 搜索：后台请求，过期结果丢弃
    '=====================================================================

    Private Sub RefreshLibraryAsync(AutoPlay As Boolean)
        If Not Provider.IsLoggedIn Then
            ShowAccountLibraryEmpty("请先扫码登录酷狗音乐，再读取账号歌单。")
            Return
        End If
        _libraryVersion += 1
        Dim Version As Integer = _libraryVersion
        If _libraryCts IsNot Nothing Then Try : _libraryCts.Cancel() : Catch : End Try
        _libraryCts = New CancellationTokenSource()
        Dim Token As CancellationToken = _libraryCts.Token
        BtnRefreshLibrary.IsEnabled = False
        BtnPlayAll.IsEnabled = False
        LabLibraryStatus.Text = If(_library Is Nothing, "正在读取账号的「我喜欢」和收藏歌单…", "正在刷新账号歌单，已缓存的内容仍可使用…")
        Task.Run(
            Sub()
                Try
                    Dim Snapshot As MusicLibrarySnapshot = Provider.RefreshLibrary(Token)
                    Post(
                        Sub()
                            If Version <> _libraryVersion Then Return
                            BtnRefreshLibrary.IsEnabled = True
                            BtnPlayAll.IsEnabled = True
                            _library = Snapshot
                            ApplyLibraryToUi(Snapshot, AutoPlay)
                        End Sub)
                Catch ex As OperationCanceledException
                    Post(Sub() If Version = _libraryVersion Then BtnRefreshLibrary.IsEnabled = True)
                Catch ex As Exception
                    Post(
                        Sub()
                            If Version <> _libraryVersion Then Return
                            BtnRefreshLibrary.IsEnabled = True
                            BtnPlayAll.IsEnabled = (_library IsNot Nothing)
                            HandleUiFailure(ex, "账号歌单刷新失败，当前显示上次缓存。")
                            If _library Is Nothing Then
                                LabLibraryStatus.Text = "账号歌单暂时不可用；没有可显示的本机缓存。"
                            Else
                                RenderLibraryRows()
                            End If
                        End Sub)
                End Try
            End Sub)
    End Sub

    Private Sub ApplyLibraryToUi(Snapshot As MusicLibrarySnapshot, AutoPlay As Boolean)
        If Snapshot Is Nothing OrElse Snapshot.Playlists Is Nothing Then Return
        Dim OldId As String = ""
        If CmbPlaylists.SelectedIndex >= 0 AndAlso CmbPlaylists.SelectedIndex < PlaylistCount() Then OldId = _library.Playlists(CmbPlaylists.SelectedIndex).Id
        _library = Snapshot
        _updatingPlaylists = True
        Try
            CmbPlaylists.ItemsSource = Snapshot.Playlists.Select(Function(P) P.DisplayName).ToList()
            Dim Selection As Integer = Snapshot.Playlists.FindIndex(Function(P) P.Id = OldId)
            If Selection < 0 Then Selection = Snapshot.Playlists.FindIndex(Function(P) P.IsLiked)
            If Selection < 0 AndAlso Snapshot.Playlists.Count > 0 Then Selection = 0
            CmbPlaylists.SelectedIndex = Selection
        Finally
            _updatingPlaylists = False
        End Try
        _libraryVisible = 100
        RenderLibraryRows()
        BtnRefreshLibrary.IsEnabled = True
        BtnPlayAll.IsEnabled = Snapshot.Playlists.Count > 0
        If Snapshot.Playlists.Count = 0 Then
            LabLibraryStatus.Text = "账号里没有可读取的「我喜欢」或收藏歌单。"
        Else
            Dim Liked As MusicPlaylist = Snapshot.Playlists.FirstOrDefault(Function(P) P.IsLiked)
            LabLibraryStatus.Text = $"已读取 {Snapshot.Playlists.Count} 个歌单" & If(Liked IsNot Nothing, "，默认优先显示「我喜欢」。", "。") & $" 本机缓存更新于 {Snapshot.UpdatedAtUtc.ToLocalTime():HH:mm}。"
        End If
        If AutoPlay Then
            Dim Start As Integer = Math.Max(0, CmbPlaylists.SelectedIndex)
            If Start < Snapshot.Playlists.Count Then PlayLibraryAt(Start)
        End If
    End Sub

    Private Function PlaylistCount() As Integer
        If _library Is Nothing OrElse _library.Playlists Is Nothing Then Return 0
        Return _library.Playlists.Count
    End Function

    Private Sub BtnRefreshLibrary_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRefreshLibrary.Click
        RefreshLibraryAsync(False)
    End Sub

    Private Sub CmbPlaylists_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles CmbPlaylists.SelectionChanged
        If _updatingPlaylists Then Return
        _libraryVisible = 100
        RenderLibraryRows()
    End Sub

    Private Sub BtnPlayAll_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnPlayAll.Click
        PlayLibraryAt(Math.Max(0, CmbPlaylists.SelectedIndex))
    End Sub

    Private Sub PlayLibraryAt(PlaylistIndex As Integer)
        If _library Is Nothing OrElse PlaylistIndex < 0 OrElse PlaylistIndex >= _library.Playlists.Count Then Return
        Dim Entry As MusicPlaylist = _library.Playlists(PlaylistIndex)
        Dim Tracks As List(Of MusicTrack) = Nothing
        If Not _library.TracksByPlaylist.TryGetValue(Entry.Id, Tracks) OrElse Tracks Is Nothing OrElse Tracks.Count = 0 Then
            ShowHint("这个歌单里没有可显示的标准歌曲。", MyHint.Themes.Yellow)
            Return
        End If
        Player.PlayQueue(Tracks, 0)
    End Sub

    Private Sub BtnLibraryMore_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnLibraryMore.Click
        _libraryVisible += 100
        RenderLibraryRows()
    End Sub

    Private Sub BtnSearch_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSearch.Click
        BeginSearch(False)
    End Sub

    Private Sub TxtSearch_KeyDown(sender As Object, e As KeyEventArgs) Handles TxtSearch.KeyDown
        If e.Key = Key.Enter Then
            e.Handled = True
            BeginSearch(False)
        End If
    End Sub

    Private Sub BtnSearchMore_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnSearchMore.Click
        If _searchMore AndAlso Not String.IsNullOrWhiteSpace(_searchQuery) Then BeginSearch(True)
    End Sub

    Private Sub BeginSearch(LoadMore As Boolean)
        Dim QueryText As String = If(TxtSearch.Text, "").Trim()
        If QueryText.Length = 0 Then
            ShowHint("请先输入歌名、歌手或关键词。", MyHint.Themes.Yellow)
            Return
        End If
        If LoadMore AndAlso (Not _searchMore OrElse String.IsNullOrWhiteSpace(_searchQuery)) Then Return
        Dim NextPage As Integer = If(LoadMore, _searchPage + 1, 1)
        Dim SearchFor As String = If(LoadMore, _searchQuery, QueryText)
        _searchVersion += 1
        Dim Version As Integer = _searchVersion
        If _searchCts IsNot Nothing Then Try : _searchCts.Cancel() : Catch : End Try
        _searchCts = New CancellationTokenSource()
        Dim Token As CancellationToken = _searchCts.Token
        BtnSearch.IsEnabled = False
        BtnSearchMore.IsEnabled = False
        LabSearchStatus.Text = If(LoadMore, $"正在加载第 {NextPage} 页…", $"正在搜索「{SearchFor}」…")
        If Not LoadMore Then
            _searchTracks.Clear()
            PanSearchResults.Children.Clear()
            _searchStatusBlocks.Clear()
            _searchQuery = SearchFor
            _searchPage = 0
            _searchMore = False
            BtnSearchMore.Visibility = Visibility.Collapsed
        End If
        Task.Run(
            Sub()
                Try
                    Dim Result As MusicSearchPage = Provider.Search(SearchFor, NextPage, Token)
                    Post(
                        Sub()
                            If Version <> _searchVersion Then Return
                            BtnSearch.IsEnabled = True
                            BtnSearchMore.IsEnabled = True
                            For Each Track In Result.Tracks
                                If Not _searchTracks.Any(Function(T) String.Equals(T.Id, Track.Id, StringComparison.Ordinal)) Then _searchTracks.Add(Track)
                            Next
                            _searchPage = Result.Page
                            _searchMore = Result.HasMore
                            RenderSearchRows()
                            If _searchTracks.Count = 0 Then
                                LabSearchStatus.Text = $"没有找到「{SearchFor}」相关歌曲。"
                            Else
                                LabSearchStatus.Text = $"「{SearchFor}」 · 已加载 {_searchTracks.Count} 首" & If(Result.Total > 0, $" / 约 {Result.Total} 首", "") & "。点击「播放」会用当前结果替换队列；点击「入队」追加到当前队列。"
                            End If
                            BtnSearchMore.Visibility = If(_searchMore, Visibility.Visible, Visibility.Collapsed)
                        End Sub)
                Catch ex As OperationCanceledException
                    Post(Sub() If Version = _searchVersion Then BtnSearch.IsEnabled = True)
                Catch ex As Exception
                    Post(
                        Sub()
                            If Version <> _searchVersion Then Return
                            BtnSearch.IsEnabled = True
                            BtnSearchMore.IsEnabled = True
                            If Not LoadMore Then LabSearchStatus.Text = "本次搜索已停止；没有自动循环重试。"
                            HandleUiFailure(ex, "酷狗搜索暂时不可用，请稍后手动重试。")
                        End Sub)
                End Try
            End Sub)
    End Sub

    '=====================================================================
    ' 列表项：PCL Border/TextBlock 容器 + MyButton，样式来自主题资源
    '=====================================================================

    Private Sub RenderSearchRows()
        PanSearchResults.Children.Clear()
        _searchStatusBlocks.Clear()
        For Index = 0 To _searchTracks.Count - 1
            Dim Track As MusicTrack = _searchTracks(Index)
            Dim CapturedIndex As Integer = Index
            Dim Row As Border = BuildTrackRow(Track, _searchStatusBlocks, Sub() Player.PlayQueue(_searchTracks, CapturedIndex), Sub() AddTrackToQueue(Track))
            PanSearchResults.Children.Add(Row)
        Next
    End Sub

    Private Sub RenderLibraryRows()
        PanLibraryResults.Children.Clear()
        _libraryStatusBlocks.Clear()
        If _library Is Nothing OrElse CmbPlaylists.SelectedIndex < 0 OrElse CmbPlaylists.SelectedIndex >= _library.Playlists.Count Then
            BtnLibraryMore.Visibility = Visibility.Collapsed
            Return
        End If
        Dim Entry As MusicPlaylist = _library.Playlists(CmbPlaylists.SelectedIndex)
        Dim Tracks As List(Of MusicTrack) = Nothing
        If Not _library.TracksByPlaylist.TryGetValue(Entry.Id, Tracks) OrElse Tracks Is Nothing Then Tracks = New List(Of MusicTrack)
        Dim Shown As Integer = Math.Min(_libraryVisible, Tracks.Count)
        For Index = 0 To Shown - 1
            Dim Track As MusicTrack = Tracks(Index)
            Dim CapturedIndex As Integer = Index
            Dim CurrentTracks As List(Of MusicTrack) = Tracks
            Dim Row As Border = BuildTrackRow(Track, _libraryStatusBlocks, Sub() Player.PlayQueue(CurrentTracks, CapturedIndex), Sub() AddTrackToQueue(Track))
            PanLibraryResults.Children.Add(Row)
        Next
        BtnLibraryMore.Visibility = If(Shown < Tracks.Count, Visibility.Visible, Visibility.Collapsed)
        BtnLibraryMore.Text = $"显示更多歌曲（已显示 {Shown} / {Tracks.Count}）"
        LabLibraryStatus.Text = $"{Entry.DisplayName} · {Tracks.Count} 首 · 缓存更新于 {_library.UpdatedAtUtc.ToLocalTime():HH:mm}。播放时逐首取址，无权益/试听/格式不支持会标明原因并跳过。"
        If Tracks.Count = 0 Then
            Dim EmptyText As New TextBlock With {.Text = "这个歌单里没有可用的歌曲条目。", .Margin = New Thickness(4, 8, 0, 2), .FontSize = 12.5}
            EmptyText.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray2")
            PanLibraryResults.Children.Add(EmptyText)
        End If
    End Sub

    Private Function BuildTrackRow(Track As MusicTrack, StatusMap As Dictionary(Of TextBlock, MusicTrack), PlayAction As Action, QueueAction As Action) As Border
        Dim Row As New Border With {.CornerRadius = New CornerRadius(6), .Padding = New Thickness(11, 7, 8, 7), .Margin = New Thickness(0, 4, 0, 0)}
        Row.SetResourceReference(Border.BackgroundProperty, "ColorBrushSemiTransparent")
        Dim Layout As New Grid()
        Layout.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
        Layout.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(175)})
        Layout.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        Layout.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
        Dim TextStack As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center, .Margin = New Thickness(0, 0, 10, 0)}
        Dim Title As New TextBlock With {.Text = Track.Title, .FontSize = 13.5, .FontWeight = FontWeights.Bold, .TextTrimming = TextTrimming.CharacterEllipsis}
        Title.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrush1")
        Dim Subtitle As New TextBlock With {.Text = Track.Subtitle, .FontSize = 12, .Margin = New Thickness(0, 2, 0, 0), .TextTrimming = TextTrimming.CharacterEllipsis}
        Subtitle.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray2")
        TextStack.Children.Add(Title)
        TextStack.Children.Add(Subtitle)
        Layout.Children.Add(TextStack)
        Dim Status As New TextBlock With {.Text = Track.StatusLine, .FontSize = 12, .VerticalAlignment = VerticalAlignment.Center, .HorizontalAlignment = HorizontalAlignment.Right, .Margin = New Thickness(8, 0, 8, 0), .TextTrimming = TextTrimming.CharacterEllipsis, .ToolTip = Track.StatusLine}
        Status.SetResourceReference(TextBlock.ForegroundProperty, "ColorBrushGray2")
        Grid.SetColumn(Status, 1)
        Layout.Children.Add(Status)
        StatusMap(Status) = Track
        Dim BtnPlay As New MyButton With {.Text = "播放", .Height = 28, .Padding = New Thickness(12, 3, 12, 3), .ColorType = MyButton.ColorState.Highlight, .ToolTip = "用当前列表替换播放队列并从此歌开始"}
        Grid.SetColumn(BtnPlay, 2)
        AddHandler BtnPlay.Click, Sub(sender As Object, ev As MouseButtonEventArgs) PlayAction()
        Layout.Children.Add(BtnPlay)
        Dim BtnAdd As New MyButton With {.Text = "加入队列", .Height = 28, .Padding = New Thickness(10, 3, 10, 3), .Margin = New Thickness(7, 0, 0, 0), .ToolTip = "追加到当前播放队列，不打断正在播放的歌曲"}
        Grid.SetColumn(BtnAdd, 3)
        AddHandler BtnAdd.Click, Sub(sender As Object, ev As MouseButtonEventArgs) QueueAction()
        Layout.Children.Add(BtnAdd)
        Row.Child = Layout
        Return Row
    End Function

    Private Sub AddTrackToQueue(Track As MusicTrack)
        If Player.AddToQueue(Track) Then
            ShowHint("已加入当前队列：" & Track.Title & " · 共 " & Player.QueueCount & " 首。", MyHint.Themes.Blue)
        Else
            ShowHint("当前队列里已经有这首歌。", MyHint.Themes.Yellow)
        End If
    End Sub

    Private Sub RefreshTrackTexts()
        For Each Pair In _searchStatusBlocks
            Dim Text As String = Pair.Value.StatusLine
            Pair.Key.Text = Text
            Pair.Key.ToolTip = Text
        Next
        For Each Pair In _libraryStatusBlocks
            Dim Text As String = Pair.Value.StatusLine
            Pair.Key.Text = Text
            Pair.Key.ToolTip = Text
        Next
    End Sub

    '=====================================================================
    ' 播放器 UI 与进度定时器
    '=====================================================================

    Private Sub Player_Changed()
        Post(
            Sub()
                RefreshPlaybackUi()
                RefreshTrackTexts()
            End Sub)
    End Sub

    Private Sub RefreshPlaybackUi()
        Dim Track As MusicTrack = Player.CurrentTrack
        If Track Is Nothing Then
            LabNowTitle.Text = "暂无播放"
            LabNowSub.Text = "队列为空"
        Else
            LabNowTitle.Text = Track.Title
            LabNowSub.Text = Track.ArtistText & If(Track.Album.Length > 0, " · " & Track.Album, "")
        End If
        LabPlaybackStatus.Text = Player.Message
        Select Case Player.Status
            Case MusicPlayerStatus.Playing
                BtnPlayPause.Text = "暂停"
            Case MusicPlayerStatus.Paused
                BtnPlayPause.Text = "播放"
            Case Else
                BtnPlayPause.Text = "播放"
        End Select
        BtnLoop.Text = If(Player.LoopMode = MusicLoopMode.One, "单曲循环", "列表循环")
        LabQueue.Text = "队列 " & Player.QueueCount & " 首" & If(Player.CurrentIndex >= 0 AndAlso Player.QueueCount > 0, $" · {Player.CurrentIndex + 1}/{Player.QueueCount}", "")
        If Not _updatingVolume AndAlso Environment.TickCount - _lastUserVolumeTick > 800 Then
            _updatingVolume = True
            Try
                SldVolume.Value = Player.Volume
                LabVolume.Text = Player.Volume.ToString() & "%"
            Finally
                _updatingVolume = False
            End Try
        End If
        UpdateProgressOnly(False)
    End Sub

    Private Sub UiTimer_Tick(sender As Object, e As EventArgs)
        UpdateProgressOnly(True)
    End Sub

    Private Sub UpdateProgressOnly(FromTimer As Boolean)
        If _updatingProgress Then Return
        If FromTimer AndAlso Environment.TickCount - _lastUserProgressTick < 900 Then Return
        Dim Duration As Long = Math.Max(0, Player.DurationMs)
        Dim Position As Long = Math.Max(0, Math.Min(Duration, Player.PositionMs))
        Dim TotalSeconds As Integer = Math.Max(1, CInt(Math.Min(Integer.MaxValue, Duration \ 1000)))
        _updatingProgress = True
        Try
            If SldProgress.MaxValue <> TotalSeconds Then SldProgress.MaxValue = TotalSeconds
            SldProgress.Value = CInt(Math.Min(TotalSeconds, Position \ 1000))
            LabPosition.Text = MusicTrack.FormatDuration(Position)
            LabDuration.Text = MusicTrack.FormatDuration(Duration)
        Finally
            _updatingProgress = False
        End Try
    End Sub

    Private Sub SldProgress_Change(sender As Object, user As Boolean) Handles SldProgress.Change
        If _updatingProgress Then Return
        _lastUserProgressTick = Environment.TickCount
        Player.SeekMs(CLng(SldProgress.Value) * 1000)
    End Sub

    Private Sub SldVolume_Change(sender As Object, user As Boolean) Handles SldVolume.Change
        If _updatingVolume Then Return
        _lastUserVolumeTick = Environment.TickCount
        LabVolume.Text = SldVolume.Value.ToString() & "%"
        Player.SetVolume(SldVolume.Value)
    End Sub

    Private Sub BtnPlayPause_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnPlayPause.Click
        Player.TogglePlayPause()
    End Sub

    Private Sub BtnPrevious_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnPrevious.Click
        Player.PreviousTrack()
    End Sub

    Private Sub BtnNext_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnNext.Click
        Player.NextTrack()
    End Sub

    Private Sub BtnLoop_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnLoop.Click
        Player.ToggleLoopMode()
    End Sub

    Private Sub BtnStop_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnStop.Click
        Player.StopPlayback()
    End Sub
End Class
