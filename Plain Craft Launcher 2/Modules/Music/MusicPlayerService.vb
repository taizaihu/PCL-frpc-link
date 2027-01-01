''' <summary>
''' 应用级音乐队列：负责「取址 → 可播性判定 → 缓存 → 独立引擎播放」，与任何页面生命周期解耦。
''' 页面只订阅变化并调用这里的方法；后台线程不直接操作 WPF 控件。
''' </summary>
Public NotInheritable Class MusicPlayerService
    Public Shared ReadOnly Instance As New MusicPlayerService()
    Public Event Changed As Action

    Private ReadOnly _sync As New Object()
    Private ReadOnly _engine As New IndependentAudioEngine()
    Private ReadOnly _provider As IMusicProvider = MusicProviderRegistry.Kugou
    Private _queue As New List(Of MusicTrack)
    Private _index As Integer = -1
    Private _current As MusicTrack = Nothing
    Private _status As MusicPlayerStatus = MusicPlayerStatus.Stopped
    Private _message As String = "登录酷狗音乐后即可播放完整标准 MP3。"
    Private _failureKind As MusicAvailability = MusicAvailability.Unknown
    Private _generation As Integer = 0
    Private _operation As CancellationTokenSource = Nothing
    Private _loopMode As MusicLoopMode
    Private _volume As Integer
    Private _prefs As MusicPlayerPreferences

    Private Sub New()
        _prefs = MusicSessionStore.LoadPreferences()
        _volume = _prefs.Volume
        _loopMode = _prefs.LoopMode
        _engine.SetVolume(_volume)
    End Sub

    Public ReadOnly Property Provider As IMusicProvider
        Get
            Return _provider
        End Get
    End Property
    Public ReadOnly Property Status As MusicPlayerStatus
        Get
            SyncLock _sync
                Return _status
            End SyncLock
        End Get
    End Property
    Public ReadOnly Property CurrentTrack As MusicTrack
        Get
            SyncLock _sync
                Return _current
            End SyncLock
        End Get
    End Property
    Public ReadOnly Property CurrentIndex As Integer
        Get
            SyncLock _sync
                Return _index
            End SyncLock
        End Get
    End Property
    Public ReadOnly Property QueueCount As Integer
        Get
            SyncLock _sync
                Return _queue.Count
            End SyncLock
        End Get
    End Property
    Public ReadOnly Property Message As String
        Get
            SyncLock _sync
                Return _message
            End SyncLock
        End Get
    End Property
    Public ReadOnly Property FailureKind As MusicAvailability
        Get
            SyncLock _sync
                Return _failureKind
            End SyncLock
        End Get
    End Property
    Public ReadOnly Property Volume As Integer
        Get
            SyncLock _sync
                Return _volume
            End SyncLock
        End Get
    End Property
    Public ReadOnly Property LoopMode As MusicLoopMode
        Get
            SyncLock _sync
                Return _loopMode
            End SyncLock
        End Get
    End Property
    Public ReadOnly Property PositionMs As Long
        Get
            Return _engine.PositionMs
        End Get
    End Property
    Public ReadOnly Property DurationMs As Long
        Get
            Dim FromEngine As Long = _engine.DurationMs
            If FromEngine > 0 Then Return FromEngine
            Dim Track As MusicTrack = CurrentTrack
            Return If(Track Is Nothing, 0, Track.DurationMs)
        End Get
    End Property
    Public ReadOnly Property QueueSnapshot As List(Of MusicTrack)
        Get
            SyncLock _sync
                Return New List(Of MusicTrack)(_queue)
            End SyncLock
        End Get
    End Property

    Private Sub RaiseChanged()
        Try
            RaiseEvent Changed()
        Catch
        End Try
    End Sub

    Private Function CancelCurrentLocked() As Integer
        _generation += 1
        If _operation IsNot Nothing Then
            Try : _operation.Cancel() : Catch : End Try
        End If
        Return _generation
    End Function

    Private Function IsCurrent(Generation As Integer, Token As CancellationToken) As Boolean
        SyncLock _sync
            Return Generation = _generation AndAlso Not Token.IsCancellationRequested
        End SyncLock
    End Function

    ''' <summary>用指定列表替换当前队列并从 startIndex 开始；首曲不可播时按列表循环顺序尝试，全部无权益则停止。</summary>
    Public Sub PlayQueue(Tracks As IEnumerable(Of MusicTrack), StartIndex As Integer)
        If Tracks Is Nothing Then Return
        Dim NewQueue As List(Of MusicTrack) = Tracks.Where(Function(T) T IsNot Nothing AndAlso T.Platform = MusicPlatformKind.Kugou AndAlso Not String.IsNullOrEmpty(T.Id)).ToList()
        If NewQueue.Count = 0 Then
            SyncLock _sync
                _message = "当前列表没有酷狗歌曲。"
            End SyncLock
            RaiseChanged()
            Return
        End If
        StartIndex = Math.Max(0, Math.Min(NewQueue.Count - 1, StartIndex))
        Dim Generation As Integer
        Dim Token As CancellationToken
        MusicPlayer.MarkCloudAudio()
        _engine.StopPlayback()
        SyncLock _sync
            Generation = CancelCurrentLocked()
            _operation = New CancellationTokenSource()
            Token = _operation.Token
            _queue = NewQueue
            _index = StartIndex
            _current = NewQueue(StartIndex)
            _status = MusicPlayerStatus.Resolving
            _failureKind = MusicAvailability.Unknown
            _message = "正在获取播放地址…"
        End SyncLock
        RaiseChanged()
        Task.Run(Sub() PlayWorker(Generation, Token, StartIndex))
    End Sub

    Public Function AddToQueue(Track As MusicTrack) As Boolean
        If Track Is Nothing OrElse Track.Platform <> MusicPlatformKind.Kugou Then Return False
        Dim Added As Boolean = False
        SyncLock _sync
            If Not _queue.Any(Function(T) String.Equals(T.Id, Track.Id, StringComparison.Ordinal)) Then
                _queue.Add(Track)
                Added = True
                If _index < 0 Then _index = _queue.Count - 1
                _message = "已加入当前队列：" & Track.Title
            End If
        End SyncLock
        If Added Then RaiseChanged()
        Return Added
    End Function

    Public Sub RestartAt(NewIndex As Integer)
        Dim Generation As Integer
        Dim Token As CancellationToken
        Dim Valid As Boolean = False
        MusicPlayer.MarkCloudAudio()
        _engine.StopPlayback()
        SyncLock _sync
            If _queue.Count = 0 Then Return
            NewIndex = ((NewIndex Mod _queue.Count) + _queue.Count) Mod _queue.Count
            Generation = CancelCurrentLocked()
            _operation = New CancellationTokenSource()
            Token = _operation.Token
            _index = NewIndex
            _current = _queue(NewIndex)
            _status = MusicPlayerStatus.Resolving
            _failureKind = MusicAvailability.Unknown
            _message = "正在获取播放地址…"
            Valid = True
        End SyncLock
        If Not Valid Then Return
        RaiseChanged()
        Task.Run(Sub() PlayWorker(Generation, Token, NewIndex))
    End Sub

    Public Sub NextTrack()
        Dim Target As Integer
        SyncLock _sync
            If _queue.Count = 0 Then Return
            Target = (_index + 1) Mod _queue.Count
        End SyncLock
        RestartAt(Target)
    End Sub

    Public Sub PreviousTrack()
        SyncLock _sync
            If _queue.Count = 0 Then Return
        End SyncLock
        If PositionMs > 3000 AndAlso (Status = MusicPlayerStatus.Playing OrElse Status = MusicPlayerStatus.Paused) Then
            SeekMs(0)
            Return
        End If
        Dim Target As Integer
        SyncLock _sync
            Target = (_index - 1 + _queue.Count) Mod _queue.Count
        End SyncLock
        RestartAt(Target)
    End Sub

    Public Sub TogglePlayPause()
        Dim ActionState As MusicPlayerStatus
        SyncLock _sync
            ActionState = _status
        End SyncLock
        If ActionState = MusicPlayerStatus.Playing Then
            If _engine.Pause() Then
                SyncLock _sync
                    If _status = MusicPlayerStatus.Playing Then _status = MusicPlayerStatus.Paused
                End SyncLock
                RaiseChanged()
            End If
        ElseIf ActionState = MusicPlayerStatus.Paused Then
            If _engine.ResumePlayback() Then
                SyncLock _sync
                    If _status = MusicPlayerStatus.Paused Then _status = MusicPlayerStatus.Playing
                End SyncLock
                RaiseChanged()
            End If
        ElseIf ActionState = MusicPlayerStatus.Stopped OrElse ActionState = MusicPlayerStatus.Failed Then
            Dim Target As Integer = Math.Max(0, CurrentIndex)
            RestartAt(Target)
        End If
    End Sub

    Public Sub SeekMs(Milliseconds As Long)
        If _engine.Seek(Milliseconds) Then RaiseChanged()
    End Sub

    Public Sub SetVolume(Value As Integer)
        Value = Math.Max(0, Math.Min(100, Value))
        SyncLock _sync
            _volume = Value
            _prefs.Volume = Value
        End SyncLock
        _engine.SetVolume(Value)
        MusicSessionStore.SavePreferences(_prefs)
        RaiseChanged()
    End Sub

    Public Sub ToggleLoopMode()
        SyncLock _sync
            _loopMode = If(_loopMode = MusicLoopMode.List, MusicLoopMode.One, MusicLoopMode.List)
            _prefs.LoopMode = _loopMode
        End SyncLock
        MusicSessionStore.SavePreferences(_prefs)
        RaiseChanged()
    End Sub

    Public Sub StopPlayback()
        SyncLock _sync
            CancelCurrentLocked()
            _status = MusicPlayerStatus.Stopped
            _failureKind = MusicAvailability.Unknown
            _message = "已停止。点击播放会从当前队列重新开始。"
        End SyncLock
        _engine.StopPlayback()
        MusicPlayer.ReleaseCloudAudio(True)
        RaiseChanged()
    End Sub

    ''' <summary>退出该平台账号时调用：停止、清空队列并清除当前曲，不触碰用户音频缓存与其他平台。</summary>
    Public Sub ResetAfterLogout()
        SyncLock _sync
            CancelCurrentLocked()
            _queue.Clear()
            _index = -1
            _current = Nothing
            _status = MusicPlayerStatus.Stopped
            _failureKind = MusicAvailability.Unknown
            _message = "已退出酷狗音乐，本机登录会话与账号歌单缓存已清除。"
        End SyncLock
        _engine.StopPlayback()
        MusicPlayer.ReleaseCloudAudio(True)
        RaiseChanged()
    End Sub

    ''' <summary>在后台任务里运行：解析一个候选，试听/无权益/格式不支持标记后跳过；风控立即停。</summary>
    Private Sub PlayWorker(Generation As Integer, Token As CancellationToken, StartIndex As Integer)
        Dim FailedAttempts As Integer = 0
        Dim Index As Integer = StartIndex
        Dim LastSkipReason As String = ""
        Try
            Do
                Dim Track As MusicTrack
                SyncLock _sync
                    If Not IsCurrent(Generation, Token) OrElse _queue.Count = 0 Then Return
                    If FailedAttempts >= _queue.Count Then Exit Do
                    Index = ((Index Mod _queue.Count) + _queue.Count) Mod _queue.Count
                    Track = _queue(Index)
                    _index = Index
                    _current = Track
                    _status = MusicPlayerStatus.Resolving
                    _failureKind = MusicAvailability.Unknown
                    _message = "正在取址：" & Track.Title
                End SyncLock
                RaiseChanged()

                Dim Resolution As MusicStreamResolution
                Try
                    Resolution = _provider.ResolveStream(Track, Token)
                Catch ex As OperationCanceledException
                    Return
                Catch ex As MusicRiskException
                    If Token.IsCancellationRequested OrElse Not IsCurrent(Generation, Token) Then Return
                    SetTrackResult(Track, ex.Kind, ex.UserMessage)
                    FinishTerminal(Generation, If(ex.Kind = MusicAvailability.LoginExpired, MusicAvailability.LoginExpired, ex.Kind), ex.UserMessage)
                    Return
                Catch
                    If Token.IsCancellationRequested Then Return
                    FinishTerminal(Generation, MusicAvailability.Unavailable, "播放器内部错误，已停止本次播放。")
                    Return
                End Try
                If Not IsCurrent(Generation, Token) Then Return

                If Resolution.Availability <> MusicAvailability.Playable OrElse String.IsNullOrWhiteSpace(Resolution.StreamUrl) Then
                    Dim Why As MusicAvailability = If(Resolution.Availability = MusicAvailability.Playable OrElse Resolution.Availability = MusicAvailability.Unknown, MusicAvailability.NoEntitlement, Resolution.Availability)
                    Dim Note As String = Resolution.StatusText.IfBlank(MusicTrack.AvailabilityText(Why))
                    SetTrackResult(Track, Why, Note)
                    If Why = MusicAvailability.NetworkError OrElse Why = MusicAvailability.LoginExpired OrElse Why = MusicAvailability.VerificationRequired Then
                        FinishTerminal(Generation, Why, Note)
                        Return
                    End If
                    LastSkipReason = Note
                    FailedAttempts += 1
                    Index += 1
                    Continue Do
                End If

                SyncLock _sync
                    If Not IsCurrent(Generation, Token) Then Return
                    _status = MusicPlayerStatus.Buffering
                    _message = "正在准备标准 MP3：" & Track.Title
                End SyncLock
                RaiseChanged()
                Dim Path As String = ""
                Try
                    Path = MusicAudioCache.GetOrDownload(Track, Resolution, Token)
                Catch ex As OperationCanceledException
                    Return
                Catch ex As MusicRiskException
                    If Token.IsCancellationRequested OrElse Not IsCurrent(Generation, Token) Then Return
                    If ex.Kind = MusicAvailability.FormatUnsupported Then
                        SetTrackResult(Track, ex.Kind, ex.UserMessage)
                        LastSkipReason = ex.UserMessage
                        FailedAttempts += 1
                        Index += 1
                        Continue Do
                    End If
                    FinishTerminal(Generation, ex.Kind, ex.UserMessage)
                    Return
                Catch
                    If Token.IsCancellationRequested Then Return
                    FinishTerminal(Generation, MusicAvailability.NetworkError, "标准 MP3 下载失败，请检查网络后重试。")
                    Return
                End Try
                If Not IsCurrent(Generation, Token) Then Return
                SetTrackResult(Track, MusicAvailability.Playable, "正在播放")

                Do
                    If Not IsCurrent(Generation, Token) Then Return
                    SyncLock _sync
                        If Not IsCurrent(Generation, Token) Then Return
                        _status = MusicPlayerStatus.Playing
                        _failureKind = MusicAvailability.Unknown
                        _message = "正在播放：" & Track.Title
                    End SyncLock
                    RaiseChanged()
                    Try
                        _engine.PlayFile(Path)
                    Catch ex As MusicPlaybackException
                        If Token.IsCancellationRequested OrElse Not IsCurrent(Generation, Token) Then Return
                        SetTrackResult(Track, MusicAvailability.FormatUnsupported, "音频解码或输出失败，已跳过")
                        LastSkipReason = "音频解码或输出失败"
                        FailedAttempts += 1
                        Index += 1
                        Exit Do
                    End Try
                    If Token.IsCancellationRequested OrElse Not IsCurrent(Generation, Token) OrElse _engine.WasStopRequested Then Return
                    ' 自然播完：单曲循环重放同一个已验证缓存文件；列表循环继续下一首且不消耗失败次数。
                    If LoopMode = MusicLoopMode.One Then Continue Do
                    FailedAttempts = 0
                    Index += 1
                    Exit Do
                Loop
            Loop
            If IsCurrent(Generation, Token) Then
                Dim EndText As String = "当前列表没有可完整播放的标准 MP3。"
                If Not String.IsNullOrEmpty(LastSkipReason) Then EndText &= "最近原因：" & LastSkipReason
                FinishTerminal(Generation, MusicAvailability.NoEntitlement, EndText)
            End If
        Catch ex As OperationCanceledException
            ' 切歌/停止/退出主动取消，不构成错误。
        Catch
            If IsCurrent(Generation, Token) Then FinishTerminal(Generation, MusicAvailability.Unavailable, "播放器内部错误，已停止本次播放。")
        End Try
    End Sub

    Private Sub SetTrackResult(Track As MusicTrack, Availability As MusicAvailability, Text As String)
        If Track Is Nothing Then Return
        Track.Availability = Availability
        Track.StatusText = Text
        RaiseChanged()
    End Sub

    Private Sub FinishTerminal(Generation As Integer, Kind As MusicAvailability, Text As String)
        Dim Applied As Boolean = False
        SyncLock _sync
            If Generation <> _generation Then Return
            _status = MusicPlayerStatus.Failed
            _failureKind = Kind
            _message = Text
            Applied = True
        End SyncLock
        If Applied Then
            MusicPlayer.ReleaseCloudAudio(True)
            RaiseChanged()
        End If
    End Sub
End Class

''' <summary>服务定位薄封装，避免 UI 直接接触内部令牌或播放线程。</summary>
Public Module MusicPlayer
    Public ReadOnly Property Service As MusicPlayerService
        Get
            Return MusicPlayerService.Instance
        End Get
    End Property

    Public Sub MarkCloudAudio()
        MusicAudioCoordinator.ClaimCloudAudio()
    End Sub

    Public Sub ReleaseCloudAudio(Optional Restore As Boolean = True)
        MusicAudioCoordinator.ReleaseCloudAudio(Restore)
    End Sub
End Module
