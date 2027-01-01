Imports System.Security.Cryptography
Imports System.Net
Imports System.Threading

''' <summary>
''' 只缓存酷狗正常下发的明文 MP3。缓存文件按歌曲 ID 命名，不保存带签名的地址或任何 Cookie。
''' </summary>
Public Module MusicAudioCache
    Public Const MaxAudioBytes As Long = 96L * 1024 * 1024
    Public Const MaxCacheBytes As Long = 512L * 1024 * 1024
    Private ReadOnly CacheLock As New Object()

    Public Function GetOrDownload(Track As MusicTrack, Resolution As MusicStreamResolution, Token As CancellationToken) As String
        If Track Is Nothing OrElse Resolution Is Nothing OrElse Resolution.Availability <> MusicAvailability.Playable OrElse Resolution.IsTrial Then
            Throw New MusicRiskException(MusicAvailability.NoEntitlement)
        End If
        If String.IsNullOrWhiteSpace(Resolution.StreamUrl) OrElse Not Resolution.StreamUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) Then
            Throw New MusicRiskException(MusicAvailability.NoEntitlement)
        End If
        SyncLock CacheLock
            IO.Directory.CreateDirectory(MusicSessionStore.AudioCacheDirectory)
            CleanupPartials()
            Dim Path As String = CacheFilePath(Track.Id)
            If File.Exists(Path) Then
                Try
                    If IsUsableCachedMp3(Path) Then
                        File.SetLastWriteTimeUtc(Path, DateTime.UtcNow)
                        MusicLog.Info("audio-cache", "hit", New FileInfo(Path).Length)
                        Return Path
                    End If
                Catch
                End Try
                Try : File.Delete(Path) : Catch : End Try
            End If
            Dim Temporary As String = Path & ".part-" & Guid.NewGuid().ToString("N")
            Try
                DownloadPlainMp3(Resolution.StreamUrl, Temporary, Token)
                If Not IsUsableCachedMp3(Temporary) Then Throw New MusicRiskException(MusicAvailability.FormatUnsupported, 0, "下载内容不是可解码的 MP3，已放弃播放。")
                If File.Exists(Path) Then File.Delete(Path)
                File.Move(Temporary, Path)
                File.SetLastWriteTimeUtc(Path, DateTime.UtcNow)
                TrimCache(Path)
                MusicLog.Info("audio-cache", "downloaded", New FileInfo(Path).Length)
                Return Path
            Catch ex As MusicRiskException
                SafeDelete(Temporary)
                If ex.Kind = MusicAvailability.NetworkError AndAlso Token.IsCancellationRequested Then Throw New OperationCanceledException(Token)
                Throw
            Catch ex As OperationCanceledException
                SafeDelete(Temporary)
                Throw
            Catch
                SafeDelete(Temporary)
                MusicLog.Warn("audio-cache", "download-failed")
                Throw New MusicRiskException(MusicAvailability.NetworkError, 0, "标准 MP3 下载失败，请检查网络后重试。")
            End Try
        End SyncLock
    End Function

    Private Function CacheFilePath(TrackId As String) As String
        Using Hasher = SHA256.Create()
            Dim Hash As String = BitConverter.ToString(Hasher.ComputeHash(Encoding.UTF8.GetBytes("kugou|" & TrackId & "|mp3"))).Replace("-", "").ToLowerInvariant()
            Return IO.Path.Combine(MusicSessionStore.AudioCacheDirectory, Hash & ".mp3")
        End Using
    End Function

    Private Sub DownloadPlainMp3(Url As String, Destination As String, Token As CancellationToken)
        Dim Request As HttpWebRequest = CType(WebRequest.Create(New Uri(Url)), HttpWebRequest)
        Request.Method = "GET"
        Request.AllowAutoRedirect = True
        Request.MaximumAutomaticRedirections = 4
        Request.AutomaticDecompression = DecompressionMethods.None
        Request.Timeout = 20000
        Request.ReadWriteTimeout = 20000
        Request.KeepAlive = False
        Request.UserAgent = "Mozilla/5.0"
        Request.Referer = "https://www.kugou.com/"
        Request.CookieContainer = Nothing
        Using Registration = Token.Register(
            Sub()
                Try
                    Request.Abort()
                Catch
                End Try
            End Sub)
            Try
                Using Response = CType(Request.GetResponse(), HttpWebResponse)
                    If Response.StatusCode <> HttpStatusCode.OK OrElse Not Response.ResponseUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) Then
                        Throw New MusicRiskException(MusicAvailability.NetworkError)
                    End If
                    Dim DeclaredLength As Long = Response.ContentLength
                    If DeclaredLength > MaxAudioBytes Then Throw New MusicRiskException(MusicAvailability.FormatUnsupported, 0, "音频文件超过本地缓存上限。")
                    Using Input = Response.GetResponseStream()
                        Using Output As New FileStream(Destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.SequentialScan)
                            Dim Buffer(65535) As Byte
                            Dim Total As Long = 0
                            Dim Tail(1) As Byte
                            Do
                                Token.ThrowIfCancellationRequested()
                                Dim Count As Integer = Input.Read(Buffer, 0, Buffer.Length)
                                If Count <= 0 Then Exit Do
                                Total += Count
                                If Total > MaxAudioBytes Then Throw New MusicRiskException(MusicAvailability.FormatUnsupported, 0, "音频文件超过本地缓存上限。")
                                Output.Write(Buffer, 0, Count)
                            Loop
                            Output.Flush(True)
                            If Total < 1024 Then Throw New MusicRiskException(MusicAvailability.NetworkError)
                        End Using
                    End Using
                End Using
            Catch ex As MusicRiskException
                Throw
            Catch ex As OperationCanceledException
                Throw
            Catch ex As WebException
                If Token.IsCancellationRequested Then Throw New OperationCanceledException(Token)
                Throw New MusicRiskException(MusicAvailability.NetworkError)
            End Try
        End Using
    End Sub

    Private Function IsUsableCachedMp3(Path As String) As Boolean
        Dim Info As New FileInfo(Path)
        If Not Info.Exists OrElse Info.Length < 1024 OrElse Info.Length > MaxAudioBytes Then Return False
        Dim Header(15) As Byte
        Using Input As New FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.Read)
            Dim Read As Integer = Input.Read(Header, 0, Header.Length)
            If Read < 4 Then Return False
        End Using
        ' ID3v2 标签或 MPEG 音频帧同步。仅接受标准 MP3，避免把登录页/错误文本当音频交给解码器。
        If Header(0) = &H49 AndAlso Header(1) = &H44 AndAlso Header(2) = &H33 Then Return True
        For Index = 0 To 7
            If (Header(Index) And &HE0) = &HE0 AndAlso (Header(Index + 1) And &HE0) = &HE0 Then Return True
        Next
        Return False
    End Function

    Public Sub Cleanup()
        SyncLock CacheLock
            Try
                IO.Directory.CreateDirectory(MusicSessionStore.AudioCacheDirectory)
                CleanupPartials()
            Catch
            End Try
        End SyncLock
    End Sub

    Private Sub CleanupPartials()
        Try
            For Each Path As String In IO.Directory.EnumerateFiles(MusicSessionStore.AudioCacheDirectory, "*.part-*")
                Try
                    If File.GetLastWriteTimeUtc(Path) < DateTime.UtcNow.AddMinutes(-10) Then File.Delete(Path)
                Catch
                End Try
            Next
        Catch
        End Try
    End Sub

    Private Sub TrimCache(KeepPath As String)
        Try
            Dim Files As New List(Of FileInfo)
            Dim Total As Long = 0
            For Each Path As String In IO.Directory.EnumerateFiles(MusicSessionStore.AudioCacheDirectory, "*.mp3")
                Dim Item As New FileInfo(Path)
                Total += Item.Length
                Files.Add(Item)
            Next
            If Total <= MaxCacheBytes Then Return
            For Each Item In Files.OrderBy(Function(F) F.LastWriteTimeUtc)
                If Total <= MaxCacheBytes Then Exit For
                If String.Equals(Item.FullName, KeepPath, StringComparison.OrdinalIgnoreCase) Then Continue For
                Try
                    Dim Size As Long = Item.Length
                    Item.Delete()
                    Total -= Size
                Catch
                End Try
            Next
        Catch
        End Try
    End Sub

    Private Sub SafeDelete(Path As String)
        Try
            If File.Exists(Path) Then File.Delete(Path)
        Catch
        End Try
    End Sub
End Module
