''' <summary>
''' PCL 背景音乐与酷狗播放器之间的最小音频抢占协调。
''' 在线播放器占用前台时仅暂停原背景音乐；其暂停不等于释放，停止/退出/失效才恢复本次被抢占的那一首。
''' </summary>
Public Module MusicAudioCoordinator
    Private _cloudOwnsAudio As Boolean = False
    Private _resumeBackgroundOnRelease As Boolean = False

    Public ReadOnly Property CloudOwnsAudio As Boolean
        Get
            Return _cloudOwnsAudio
        End Get
    End Property

    Public Sub ClaimCloudAudio()
        If _cloudOwnsAudio Then Return
        _resumeBackgroundOnRelease = (MusicState = MusicStates.Play)
        _cloudOwnsAudio = True
        If _resumeBackgroundOnRelease Then MusicPause()
        MusicLog.Info("audio-focus", "cloud-claimed")
    End Sub

    ''' <summary>释放云端音乐焦点；只有 Claim 时确实在播放且未被用户主动停掉的原背景音乐才会恢复。</summary>
    Public Sub ReleaseCloudAudio(Optional RestoreBackground As Boolean = True)
        If Not _cloudOwnsAudio Then Return
        Dim ShouldResume As Boolean = RestoreBackground AndAlso _resumeBackgroundOnRelease
        _resumeBackgroundOnRelease = False
        _cloudOwnsAudio = False
        If ShouldResume AndAlso MusicState = MusicStates.Pause Then MusicResume()
        MusicLog.Info("audio-focus", "cloud-released")
    End Sub
End Module
