Imports NAudio.Wave

Public Class MusicPlaybackException
    Inherits Exception

    Public Sub New(Message As String)
        MyBase.New(Message)
    End Sub
End Class

''' <summary>
''' 与 PCL 原背景音乐完全独立的 NAudio 播放引擎。只接受本地标准 MP3 文件，
''' 块级进度/暂停/拖动由本实例自己的 WaveOutEvent 和 AudioFileReader 管理。
''' </summary>
Public NotInheritable Class IndependentAudioEngine
    Implements IDisposable

    Private ReadOnly _sync As New Object()
    Private _wave As WaveOutEvent = Nothing
    Private _reader As AudioFileReader = Nothing
    Private _stopRequested As Boolean = False
    Private _stopSignal As ManualResetEventSlim = Nothing
    Private _endedSignal As New ManualResetEventSlim(True)
    Private _ownerThread As Integer = 0
    Private _state As MusicPlayerStatus = MusicPlayerStatus.Stopped
    Private _positionMs As Long = 0
    Private _durationMs As Long = 0
    Private _volume As Integer = 50
    Private _disposed As Boolean = False

    Public ReadOnly Property State As MusicPlayerStatus
        Get
            SyncLock _sync
                Return _state
            End SyncLock
        End Get
    End Property

    Public ReadOnly Property PositionMs As Long
        Get
            SyncLock _sync
                Return _positionMs
            End SyncLock
        End Get
    End Property

    Public ReadOnly Property DurationMs As Long
        Get
            SyncLock _sync
                Return _durationMs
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

    Public ReadOnly Property WasStopRequested As Boolean
        Get
            SyncLock _sync
                Return _stopRequested
            End SyncLock
        End Get
    End Property

    ''' <summary>在调用线程上阻塞直到自然播完或被 Stop 取消；切歌前由服务先调用 Stop。</summary>
    Public Sub PlayFile(Path As String)
        Dim Signal As New ManualResetEventSlim(False)
        Dim Output As WaveOutEvent = Nothing
        Dim Input As AudioFileReader = Nothing
        SyncLock _sync
            If _disposed Then Throw New ObjectDisposedException(NameOf(IndependentAudioEngine))
            _stopRequested = False
            _stopSignal = Signal
            _endedSignal.Reset()
            _ownerThread = Thread.CurrentThread.ManagedThreadId
            _positionMs = 0
            _durationMs = 0
        End SyncLock
        Try
            Output = New WaveOutEvent()
            Output.DeviceNumber = -1
            Input = New AudioFileReader(Path)
            Dim Duration As Long = CLng(Math.Max(0, Input.TotalTime.TotalMilliseconds))
            If Duration <= 0 Then Throw New MusicPlaybackException("音频文件没有有效时长。")
            SyncLock _sync
                _reader = Input
                _wave = Output
                _durationMs = Duration
                _positionMs = 0
#Disable Warning BC40008
                Output.Volume = _volume / 100.0F
#Enable Warning BC40008
                Output.Init(Input)
                Output.Play()
                _state = MusicPlayerStatus.Playing
            End SyncLock
            Do
                If Signal.IsSet Then Exit Do
                Dim Current As Long = CLng(Math.Max(0, Input.CurrentTime.TotalMilliseconds))
                Dim CurrentState As PlaybackState
                SyncLock _sync
                    _positionMs = Math.Min(Current, Duration)
                    CurrentState = Output.PlaybackState
                End SyncLock
                If CurrentState = PlaybackState.Stopped Then Exit Do
                Signal.Wait(80)
            Loop
            SyncLock _sync
                _positionMs = Math.Min(Input.CurrentTime.TotalMilliseconds, Duration)
                If Not _stopRequested Then _positionMs = _durationMs
            End SyncLock
        Catch ex As MusicPlaybackException
            Throw
        Catch ex As Exception
            MusicLog.Warn("audio-engine", "playback-failed")
            Throw New MusicPlaybackException("音频播放失败：设备不可用或 MP3 无法解码。")
        Finally
            SyncLock _sync
                _wave = Nothing
                _reader = Nothing
                _ownerThread = 0
                _state = MusicPlayerStatus.Stopped
                _stopSignal = Nothing
            End SyncLock
            If Output IsNot Nothing Then
                Try : Output.Stop() : Catch : End Try
                Try : Output.Dispose() : Catch : End Try
            End If
            If Input IsNot Nothing Then
                Try : Input.Dispose() : Catch : End Try
            End If
            _endedSignal.Set()
        End Try
    End Sub

    Public Function Pause() As Boolean
        SyncLock _sync
            If _state <> MusicPlayerStatus.Playing OrElse _wave Is Nothing Then Return False
            Try
                _wave.Pause()
                _state = MusicPlayerStatus.Paused
                MusicLog.Info("audio-engine", "paused")
                Return True
            Catch
                Return False
            End Try
        End SyncLock
    End Function

    Public Function ResumePlayback() As Boolean
        SyncLock _sync
            If _state <> MusicPlayerStatus.Paused OrElse _wave Is Nothing Then Return False
            Try
                _wave.Play()
                _state = MusicPlayerStatus.Playing
                MusicLog.Info("audio-engine", "resumed")
                Return True
            Catch
                Return False
            End Try
        End SyncLock
    End Function

    Public Function Seek(Milliseconds As Long) As Boolean
        SyncLock _sync
            If _reader Is Nothing OrElse _durationMs <= 0 Then Return False
            Try
                Dim Bounded As Long = Math.Max(0, Math.Min(_durationMs, Milliseconds))
                _reader.CurrentTime = TimeSpan.FromMilliseconds(Bounded)
                _positionMs = Bounded
                Return True
            Catch
                Return False
            End Try
        End SyncLock
    End Function

    Public Sub SetVolume(Value As Integer)
        SyncLock _sync
            _volume = Math.Max(0, Math.Min(100, Value))
            If _wave IsNot Nothing Then
                Try
#Disable Warning BC40008
                    _wave.Volume = _volume / 100.0F
#Enable Warning BC40008
                Catch
                End Try
            End If
        End SyncLock
    End Sub

    ''' <summary>停止并等待播放线程释放输出设备；可从 UI 线程调用。</summary>
    Public Sub StopPlayback()
        Dim Signal As ManualResetEventSlim = Nothing
        SyncLock _sync
            Signal = _stopSignal
            _stopRequested = True
        End SyncLock
        If Signal IsNot Nothing Then
            Try : Signal.Set() : Catch : End Try
        End If
        Dim Output As WaveOutEvent
        SyncLock _sync
            Output = _wave
        End SyncLock
        If Output IsNot Nothing Then
            Try : Output.Stop() : Catch : End Try
        End If
        If _ownerThread <> Thread.CurrentThread.ManagedThreadId Then
            Try
                _endedSignal.Wait(2500)
            Catch
            End Try
        End If
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        SyncLock _sync
            If _disposed Then Return
            _disposed = True
        End SyncLock
        StopPlayback()
    End Sub
End Class
