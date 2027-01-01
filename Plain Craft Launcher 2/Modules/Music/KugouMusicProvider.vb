Imports System.Net
Imports System.Text.RegularExpressions
Imports System.Threading

''' <summary>
''' 酷狗音乐首版适配器：网页扫码会话、设备身份、续期、收藏歌单、搜索和标准 MP3 取址。
''' 所有请求从 PCL 进程直接发出；不经过本地 Node 服务、公共 API 实例或自建后台。
''' </summary>
Public NotInheritable Class KugouMusicProvider
    Implements IMusicProvider

    Private Const WebLoginAppId As String = "1014"
    Private Const WebSourceAppId As String = "2919"
    Private Const WebClientVer As String = "20000"
    Private Const QrPage As String = "https://h5.kugou.com/apps/loginQRCode/html/index.html?appid=1005&"
    Private Const StandardUserAgent As String = "Android15-1070-11083-46-0-DiscoveryDRADProtocol-wifi"
    Private Const StandardTrackerVer As String = "11430"
    Private Const StandardKeySalt As String = "57ae12eb6890223e355ccfcb74edf70d"
    Private Const LoginTokenModulus As String = "B1B1EC76A1BBDBF0D18E8CD9A87E53FA3881E2F004C67C9DDA2CA677DBEFA3D61DF8463FE12D84FF4B4699E02C9D41CAB917F5A8FB9E35580C4BDF97763A0420A476295D763EE10174E6F9EBF7DF8A77BA5B20CDA4EE705DEF5BBA3C88567B9656E52C9CD5CD95CA735FF2D25F762B133273EEEB7B4F3EA8B6DA29040F3B67CD"
    Private Const RefreshIntervalHours As Integer = 6

    Private ReadOnly _sync As New Object()
    Private _loaded As Boolean = False
    Private _session As KugouSession = Nothing
    Private _jar As CookieContainer = Nothing
    Private _device As KugouDeviceIdentity = Nothing
    Private _pendingJar As CookieContainer = Nothing
    Private _pendingKey As String = ""
    Private _pendingExpires As DateTime = DateTime.MinValue
    Private _lastQrState As String = ""
    Private _lastWebResponse As KugouHttpResponse = Nothing
    Private _riskUntilUtc As DateTime = DateTime.MinValue
    Private _riskMessage As String = ""
    Private _riskStrikes As Integer = 0

    Public ReadOnly Property Platform As MusicPlatformKind Implements IMusicProvider.Platform
        Get
            Return MusicPlatformKind.Kugou
        End Get
    End Property
    Public ReadOnly Property DisplayName As String Implements IMusicProvider.DisplayName
        Get
            Return "酷狗音乐"
        End Get
    End Property
    Public ReadOnly Property IsImplemented As Boolean Implements IMusicProvider.IsImplemented
        Get
            Return True
        End Get
    End Property
    Public ReadOnly Property IsLoggedIn As Boolean Implements IMusicProvider.IsLoggedIn
        Get
            SyncLock _sync
                EnsureLoaded()
                Return _session IsNot Nothing
            End SyncLock
        End Get
    End Property
    Public ReadOnly Property AccountName As String Implements IMusicProvider.AccountName
        Get
            SyncLock _sync
                EnsureLoaded()
                If _session Is Nothing Then Return ""
                Return If(String.IsNullOrWhiteSpace(_session.Nickname), "已登录酷狗音乐", _session.Nickname)
            End SyncLock
        End Get
    End Property
    Public ReadOnly Property AvatarUrl As String
        Get
            SyncLock _sync
                EnsureLoaded()
                Return If(_session Is Nothing, "", _session.AvatarUrl)
            End SyncLock
        End Get
    End Property
    Public ReadOnly Property RiskMessage As String Implements IMusicProvider.RiskMessage
        Get
            SyncLock _sync
                If DateTime.UtcNow < _riskUntilUtc Then
                    Dim Seconds As Integer = Math.Max(1, CInt(Math.Ceiling((_riskUntilUtc - DateTime.UtcNow).TotalSeconds)))
                    Return _riskMessage & $" 冷却剩余 {Seconds} 秒；到期后由你手动重试。"
                End If
                Return ""
            End SyncLock
        End Get
    End Property

    Private Sub EnsureLoaded()
        If _loaded Then Return
        _loaded = True
        _device = MusicSessionStore.LoadOrCreateDevice()
        _session = MusicSessionStore.LoadSession()
        _jar = MusicSessionStore.CreateCookieContainer(_session)
    End Sub

    Private Sub ThrowIfRiskPaused()
        If DateTime.UtcNow < _riskUntilUtc Then
            Dim Seconds As Integer = Math.Max(1, CInt(Math.Ceiling((_riskUntilUtc - DateTime.UtcNow).TotalSeconds)))
            Throw New MusicRiskException(MusicAvailability.VerificationRequired, 0, _riskMessage & $" 请等待冷却结束（剩余 {Seconds} 秒）后手动重试。")
        End If
    End Sub

    Private Sub TripRisk(Kind As MusicAvailability, Code As Long, Operation As String, Optional CustomText As String = "")
        Dim WaitSeconds As Integer
        If Kind = MusicAvailability.LoginExpired Then
            _riskUntilUtc = DateTime.MinValue
            _riskMessage = "酷狗登录已失效，请在播放器内重新扫码。"
        ElseIf Not String.IsNullOrEmpty(CustomText) AndAlso CustomText.Contains("频繁") Then
            _riskStrikes = Math.Min(4, _riskStrikes + 1)
            WaitSeconds = Math.Min(600, 60 * (1 << (_riskStrikes - 1)))
            _riskUntilUtc = DateTime.UtcNow.AddSeconds(WaitSeconds)
            _riskMessage = "酷狗提示请求过于频繁，已停止自动请求。请稍后再手动重试。"
        Else
            WaitSeconds = 20
            _riskUntilUtc = DateTime.UtcNow.AddSeconds(WaitSeconds)
            _riskMessage = "酷狗要求额外安全验证。请打开酷狗音乐 App 完成验证（例如播放一首歌或按提示操作），稍后手动重试；播放器不会自动刷新或更换设备指纹。"
        End If
        MusicLog.Warn(Operation, If(Kind = MusicAvailability.LoginExpired, "login-expired", "risk-paused"), Code)
        Throw New MusicRiskException(Kind, Code, _riskMessage)
    End Sub

    Private Sub MarkSuccess(Operation As String)
        _riskUntilUtc = DateTime.MinValue
        _riskMessage = ""
        _riskStrikes = 0
        MusicLog.Info(Operation, "ok")
    End Sub

    ''' <summary>传输层 429 或 SSA 头可能先于 JSON 错误码到达；同样进入冷却而不是只在界面提示一次。</summary>
    Private Sub NoteTransportRisk(ex As MusicRiskException, Operation As String)
        If ex.Kind <> MusicAvailability.VerificationRequired Then Return
        If DateTime.UtcNow < _riskUntilUtc Then Return
        Dim Message As String = If(ex.PlatformCode = 429, "请求过于频繁", "")
        TripRisk(MusicAvailability.VerificationRequired, ex.PlatformCode, Operation, Message)
    End Sub

    Private Sub InspectRoot(Root As JObject, Operation As String, RequireStatusOne As Boolean, Optional ResponseCode As Integer = 0, Optional ExpireOnRejectedToken As Boolean = True)
        Dim Code As Long = KugouJson.ErrorCode(Root)
        Dim Message As String = KugouJson.Text(Root, "error", "error_msg", "message", "msg")
        If ResponseCode = 429 OrElse Code = 429 OrElse Code = 1002 OrElse Message.Contains("频繁") OrElse Message.IndexOf("too many", StringComparison.OrdinalIgnoreCase) >= 0 Then
            TripRisk(MusicAvailability.VerificationRequired, If(Code <> 0, Code, 429), Operation, "请求过于频繁")
        End If
        If KugouJson.IsVerification(Code, Message) Then
            TripRisk(MusicAvailability.VerificationRequired, Code, Operation)
        End If
        If KugouJson.IsExpired(Code) Then
            If ExpireOnRejectedToken Then
                ExpireSavedSession(Operation, Code)
                Throw New MusicRiskException(MusicAvailability.LoginExpired, Code, _riskMessage)
            End If
            MusicLog.Warn(Operation, "renewal-not-accepted", Code)
            Throw New MusicRiskException(MusicAvailability.NetworkError, Code, "酷狗没有接受本次自动续期，当前加密会话仍保留；后续请求若确认失效会提示重新扫码。")
        End If
        If RequireStatusOne AndAlso Root("status") IsNot Nothing AndAlso KugouJson.LongValue(Root, "status") <> 1 Then
            MusicLog.Warn(Operation, "business-rejected", Code)
            Dim Detail As String
            Select Case Code
                Case 34102 : Detail = "酷狗提示当前通道版本过低（错误码 34102），需要更新登录适配协议。"
                Case 20017, 20018 : Detail = "酷狗登录已失效，请重新扫码。"
                Case Else
                    Dim Hint As String = Message
                    If Hint.Length > 100 Then Hint = Hint.Substring(0, 100)
                    Detail = "酷狗拒绝了本次请求（数字错误码 " & Code & "）。" & If(String.IsNullOrWhiteSpace(Hint), "", "平台说明：" & Hint & "。") & "已停止当前流程，请稍后由你手动重试。"
            End Select
            Throw New MusicRiskException(MusicAvailability.Unavailable, Code, Detail)
        End If
    End Sub

    Private Sub ExpireSavedSession(Operation As String, Code As Long)
        _riskUntilUtc = DateTime.MinValue
        _riskMessage = "酷狗登录已失效，请重新扫码；缓存歌单仍可离线查看。"
        _session = Nothing
        _jar = New CookieContainer()
        MusicSessionStore.ClearSession()
        MusicLog.Warn(Operation, "login-expired", Code)
    End Sub

    '=====================================================================
    ' 标准版移动客户端协议：匿名注册稳定 dfid；扫码 token 直接作为会话令牌
    '=====================================================================

    Private Function StandardBaseValues() As Dictionary(Of String, String)
        Dim Values As New Dictionary(Of String, String) From {
            {"appid", KugouCrypto.StandardAppId}, {"clientver", KugouCrypto.StandardClientVer},
            {"clienttime", (CurrentUnixMs() \ 1000).ToString(Globalization.CultureInfo.InvariantCulture)},
            {"mid", _device.Mid}, {"uuid", "-"}, {"dfid", _device.Dfid.IfBlank("-")}
        }
        If _session IsNot Nothing Then
            Values("token") = _session.Token
            Values("userid") = _session.UserId
        End If
        Return Values
    End Function

    Private Function StandardHeaders(Values As IDictionary(Of String, String), Optional Router As String = "", Optional JsonBody As Boolean = False) As Dictionary(Of String, String)
        Dim Headers As New Dictionary(Of String, String) From {
            {"User-Agent", StandardUserAgent}, {"dfid", Values("dfid")}, {"mid", Values("mid")},
            {"clienttime", Values("clienttime")}, {"kg-rc", "1"}, {"kg-rec", "1"},
            {"kg-thash", "5d816a0"}, {"kg-rf", "B9EDA08A64250DEFFBCADDEE00F8F25F"}
        }
        If Not String.IsNullOrEmpty(Router) Then Headers("x-router") = Router
        Return Headers
    End Function

    ''' <summary>标准版网关请求：Android 盐签名覆盖最终查询参数和实际发送的 JSON 文本。</summary>
    Private Function StandardJson(Url As String, Extra As IDictionary(Of String, String), Body As JObject,
                                   Cookies As CookieContainer, Router As String, Operation As String, Token As CancellationToken,
                                   Optional ContentType As String = "application/json; charset=utf-8") As JObject
        Dim Values As Dictionary(Of String, String) = StandardBaseValues()
        If Extra IsNot Nothing Then
            For Each Pair In Extra : Values(Pair.Key) = Pair.Value : Next
        End If
        Dim BodyText As String = If(Body Is Nothing, Nothing, Body.ToString(Formatting.None))
        If BodyText IsNot Nothing Then Values("signature") = KugouCrypto.SignAndroid(Values, BodyText)
        Dim Headers As Dictionary(Of String, String) = StandardHeaders(Values, Router, BodyText IsNot Nothing)
        Dim RequestUrl As String = Url & "?" & KugouCrypto.SortedQuery(Values)
        Dim Response As KugouHttpResponse = KugouHttp.Send(RequestUrl, If(BodyText Is Nothing, "GET", "POST"), BodyText, Cookies, Headers, ContentType, KugouHttp.DefaultTimeoutMs, 8 * 1024 * 1024, Token)
        Dim Root As JObject = KugouHttp.JsonFrom(Response, Operation)
        InspectRoot(Root, Operation, True, Response.StatusCode)
        Return Root
    End Function

    ''' <summary>
    ''' 首次需要时匿名注册设备，取得服务器签发的 dfid；结果随安装级 DPAPI 设备文件持久化。
    ''' 注册被要求验证时进入统一冷却并抛出，不自动重复注册。
    ''' </summary>
    Private Function EnsureDeviceRegistered(Token As CancellationToken) As Boolean
        If Not String.IsNullOrEmpty(_device.Dfid) Then Return True
        If _device Is Nothing OrElse Not _device.IsValid() Then Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "本机设备身份无效，已停止请求。")
        Try
            Dim Fingerprint As New JObject From {
                {"availableRamSize", 4983533568L}, {"availableRomSize", 48114719L}, {"availableSDSize", 48114717L},
                {"basebandVer", ""}, {"batteryLevel", 100}, {"batteryStatus", 3}, {"brand", "Redmi"},
                {"buildSerial", "unknown"}, {"device", "marble"}, {"imei", _device.Guid}, {"imsi", ""},
                {"manufacturer", "Xiaomi"}, {"uuid", _device.Guid}, {"accelerometer", False}, {"accelerometerValue", ""},
                {"gravity", False}, {"gravityValue", ""}, {"gyroscope", False}, {"gyroscopeValue", ""},
                {"light", False}, {"lightValue", ""}, {"magnetic", False}, {"magneticValue", ""},
                {"orientation", False}, {"orientationValue", ""}, {"pressure", False}, {"pressureValue", ""},
                {"step_counter", False}, {"step_counterValue", ""}, {"temperature", False}, {"temperatureValue", ""}
            }
            Dim ShortKey As String = KugouCrypto.RandomUpperAlnum(6).ToLowerInvariant()
            Dim Digest As String = KugouCrypto.Md5Hex(ShortKey, False)
            Dim AesKey As String = Digest.Substring(0, 16)
            Dim AesIv As String = Digest.Substring(16, 16)
            Dim BodyText As String = KugouCrypto.AesCbcEncryptBase64(Fingerprint.ToString(Formatting.None), AesKey, AesIv)
            Dim Portrait As String = "{""aes"":""" & ShortKey & """,""uid"":0,""token"":""""}"
            Dim Wrapped As String = KugouCrypto.RsaPkcs1Hex(Encoding.UTF8.GetBytes(Portrait), KugouCrypto.StandardPublicModulusHex)
            Dim Values As Dictionary(Of String, String) = StandardBaseValues()
            Values("part") = "1" : Values("platid") = "1" : Values("p") = Wrapped
            Values("signature") = KugouCrypto.SignAndroid(Values, BodyText)
            Dim Response As KugouHttpResponse = KugouHttp.Send("https://userservice.kugou.com/risk/v3/r_register_dev?" & KugouCrypto.SortedQuery(Values),
                "POST", BodyText, _jar, StandardHeaders(Values, "", True), "application/json;charset=utf-8", KugouHttp.DefaultTimeoutMs, 4 * 1024 * 1024, Token)
            If Response.StatusCode = 429 Then TripRisk(MusicAvailability.VerificationRequired, 429, "device-register", "请求过于频繁")
            If Response.StatusCode < 200 OrElse Response.StatusCode >= 300 Then Throw New MusicRiskException(MusicAvailability.NetworkError, Response.StatusCode)
            If Not String.IsNullOrEmpty(Response.SsaCode) Then TripRisk(MusicAvailability.VerificationRequired, 0, "device-register")
            Dim Root As JObject = Nothing
            Dim RawText As String = Response.Text().Trim()
            If RawText.StartsWith("{") Then
                Try : Root = JObject.Parse(RawText) : Catch : End Try
            End If
            If Root Is Nothing Then
                Try
                    Dim Plain As String = KugouCrypto.AesCbcDecryptBase64(Convert.ToBase64String(Response.Bytes), AesKey, AesIv)
                    Root = JObject.Parse(Plain)
                Catch
                    MusicLog.Warn("device-register", "bad-response")
                    Throw New MusicRiskException(MusicAvailability.NetworkError, 0, "设备注册响应无法解包，未获得稳定播放设备身份。")
                End Try
            End If
            InspectRoot(Root, "device-register", True, Response.StatusCode)
            Dim Data As JObject = KugouJson.Obj(Root, "data")
            Dim Registered As String = KugouJson.Text(Data, "dfid")
            If String.IsNullOrEmpty(Registered) Then Registered = KugouJson.Text(Root, "dfid")
            If String.IsNullOrEmpty(Registered) Then Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "酷狗没有返回有效的设备注册标识（dfid）。")
            _device.Dfid = Registered
            MusicSessionStore.SaveDevice(_device)
            MusicSessionStore.SetJarCookie(_jar, New Uri("https://gateway.kugou.com/"), "dfid", Registered)
            MarkSuccess("device-register")
            Return True
        Catch ex As MusicRiskException
            NoteTransportRisk(ex, "device-register")
            Throw
        Catch ex As OperationCanceledException
            Throw
        Catch
            MusicLog.Warn("device-register", "failed")
            Throw New MusicRiskException(MusicAvailability.NetworkError, 0, "设备注册暂时失败，未发送后续登录或播放请求。")
        End Try
    End Function

    '=====================================================================
    ' 扫码登录与 DPAPI 会话
    '=====================================================================

    Private Function BaseWebValues(Device As KugouDeviceIdentity, MillisecondTime As Long) As Dictionary(Of String, String)
        Return New Dictionary(Of String, String) From {
            {"appid", WebLoginAppId}, {"srcappid", WebSourceAppId}, {"clientver", WebClientVer},
            {"clienttime", MillisecondTime.ToString(Globalization.CultureInfo.InvariantCulture)},
            {"mid", Device.Guid}, {"uuid", Device.Guid}, {"dfid", "-"}
        }
    End Function

    Private Function SignedWebGet(Url As String, Values As Dictionary(Of String, String), Jar As CookieContainer,
                                  Device As KugouDeviceIdentity, Operation As String, Token As CancellationToken, Optional UpperSignature As Boolean = True) As JObject
        Dim Query As New Dictionary(Of String, String)(Values)
        Query("signature") = KugouCrypto.SignWeb(Query, "", UpperSignature)
        Dim Response As KugouHttpResponse = KugouHttp.Send(Url & "?"c & KugouCrypto.SortedQuery(Query), "GET", Nothing, Jar, Nothing, "application/x-www-form-urlencoded", KugouHttp.DefaultTimeoutMs, 3 * 1024 * 1024, Token)
        _lastWebResponse = Response
        Return KugouHttp.JsonFrom(Response, Operation)
    End Function

    Public Function CreateQr() As MusicQrSession Implements IMusicProvider.CreateQr
        SyncLock _sync
            EnsureLoaded()
            ThrowIfRiskPaused()
            Try
                Try
                    EnsureDeviceRegistered(CancellationToken.None)
                Catch ex As MusicRiskException
                    If ex.Kind = MusicAvailability.VerificationRequired OrElse ex.Kind = MusicAvailability.LoginExpired Then Throw
                    MusicLog.Warn("device-register", "deferred-for-qr", ex.PlatformCode)
                End Try
                _pendingJar = New CookieContainer()
                If Not String.IsNullOrEmpty(_device.Dfid) Then MusicSessionStore.SetJarCookie(_pendingJar, New Uri("https://login-user.kugou.com/"), "dfid", _device.Dfid)
                Dim Values As Dictionary(Of String, String) = StandardBaseValues()
                Values("appid") = "1001"
                Values("plat") = "4"
                Values("qrcode_txt") = QrPage
                Values("type") = "1"
                Values("srcappid") = WebSourceAppId
                Values.Remove("token") : Values.Remove("userid")
                Dim Root As JObject = SignedWebGet("https://login-user.kugou.com/v2/qrcode", Values, _pendingJar, _device, "qr-create", CancellationToken.None, False)
                InspectRoot(Root, "qr-create", True)
                Dim Data As JObject = KugouJson.Obj(Root, "data")
                Dim Key As String = KugouJson.Text(Data, "qrcode")
                Dim ImageText As String = KugouJson.Text(Data, "qrcode_img")
                If String.IsNullOrEmpty(Key) OrElse Not ImageText.StartsWith("data:image/png;base64,", StringComparison.OrdinalIgnoreCase) Then
                    Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "酷狗没有返回可显示的登录二维码，请稍后手动重试。")
                End If
                Dim Image As Byte() = Convert.FromBase64String(ImageText.Substring(ImageText.IndexOf(","c) + 1))
                If Image.Length = 0 OrElse Image.Length > 1024 * 1024 Then Throw New MusicRiskException(MusicAvailability.Unavailable)
                _pendingKey = Key
                _pendingExpires = DateTime.UtcNow.AddMinutes(3)
                _lastQrState = ""
                MarkSuccess("qr-create")
                Return New MusicQrSession With {.Key = Key, .ImagePng = Image, .ExpiresAtUtc = _pendingExpires}
            Catch ex As MusicRiskException
                _pendingKey = ""
                NoteTransportRisk(ex, "qr-create")
                If ex.Kind = MusicAvailability.Unavailable Then
                    MusicLog.Warn("qr-create", "unavailable", ex.PlatformCode)
                End If
                Throw
            Catch
                _pendingKey = ""
                MusicLog.Warn("qr-create", "bad-response")
                Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "酷狗登录二维码获取失败，请稍后手动重试。")
            End Try
        End SyncLock
    End Function

    Public Function PollQr(Token As CancellationToken) As MusicQrPoll Implements IMusicProvider.PollQr
        SyncLock _sync
            EnsureLoaded()
            If String.IsNullOrEmpty(_pendingKey) OrElse _pendingJar Is Nothing OrElse DateTime.UtcNow > _pendingExpires Then
                Return New MusicQrPoll With {.State = "expired"}
            End If
            ThrowIfRiskPaused()
            Try
                Dim Values As Dictionary(Of String, String) = StandardBaseValues()
                Values("appid") = KugouCrypto.StandardAppId
                Values("plat") = "4"
                Values("qrcode") = _pendingKey
                Values("srcappid") = WebSourceAppId
                Values("dev") = _device.Dev
                Values.Remove("token") : Values.Remove("userid")
                Dim Root As JObject = SignedWebGet("https://login-user.kugou.com/v2/get_userinfo_qrcode", Values, _pendingJar, _device, "qr-poll", Token, False)
                InspectRoot(Root, "qr-poll", True)
                Dim Data As JObject = KugouJson.Obj(Root, "data")
                Dim State As Long = KugouJson.LongValue(Data, "status")
                Dim StateName As String = If(State = 1, "waiting", If(State = 2, "scanned", If(State = 4, "confirmed", "expired")))
                If StateName <> _lastQrState Then
                    _lastQrState = StateName
                    MusicLog.Info("qr-poll", "state-" & StateName, State)
                End If
                If State = 1 Then Return New MusicQrPoll With {.State = "waiting"}
                If State = 2 Then Return New MusicQrPoll With {.State = "scanned"}
                If State <> 4 Then Return New MusicQrPoll With {.State = "expired"}
                Dim Info As JObject = KugouJson.Obj(Data, "userinfo")
                If Info Is Nothing Then Info = KugouJson.Obj(Data, "user_info")
                If Info Is Nothing Then Info = Data
                Dim Result As New MusicQrPoll With {
                    .State = "confirmed",
                    .UserId = KugouJson.Text(Info, "userid", "user_id").IfBlank(KugouJson.Text(Data, "userid")),
                    .QrToken = KugouJson.Text(Info, "token").IfBlank(KugouJson.Text(Data, "token")),
                    .Nickname = KugouJson.Text(Info, "nickname").IfBlank(KugouJson.Text(Data, "nickname")),
                    .AvatarUrl = KugouJson.Text(Info, "pic", "picurl").IfBlank(KugouJson.Text(Data, "pic"))
                }
                If String.IsNullOrEmpty(Result.UserId) OrElse String.IsNullOrEmpty(Result.QrToken) Then
                    Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "酷狗扫码确认信息不完整，请重新获取二维码。")
                End If
                Return Result
            Catch ex As MusicRiskException
                NoteTransportRisk(ex, "qr-poll")
                MusicLog.Warn("qr-poll", "stopped", ex.PlatformCode)
                Throw
            Catch ex As OperationCanceledException
                Throw
            Catch
                MusicLog.Warn("qr-poll", "bad-response")
                Return New MusicQrPoll With {.State = "waiting"}
            End Try
        End SyncLock
    End Function

    ''' <summary>
    ''' 标准版扫码确认后，平台直接下发 token/userid；与当前酷狗客户端保持一致，不再走已拒绝的网页换票接口。
    ''' </summary>
    Public Function CompleteQrLogin(Poll As MusicQrPoll, Token As CancellationToken) As Boolean Implements IMusicProvider.CompleteQrLogin
        SyncLock _sync
            EnsureLoaded()
            If Poll Is Nothing OrElse String.IsNullOrEmpty(Poll.UserId) OrElse String.IsNullOrEmpty(Poll.QrToken) OrElse _pendingJar Is Nothing Then
                Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "扫码会话已失效，请重新获取二维码。")
            End If
            ThrowIfRiskPaused()
            Try
                Token.ThrowIfCancellationRequested()
                Dim UserId As String = New String(Poll.UserId.Where(Function(C) C >= "0"c AndAlso C <= "9"c).ToArray())
                If String.IsNullOrWhiteSpace(Poll.QrToken) OrElse String.IsNullOrWhiteSpace(UserId) OrElse UserId = "0" Then
                    Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "酷狗扫码确认信息缺少登录令牌或账号标识，请重新获取二维码。")
                End If
                Dim NewSession As New KugouSession With {
                    .UserId = UserId, .Token = Poll.QrToken, .RefreshedAtUtc = DateTime.UtcNow,
                    .Nickname = MusicSessionStore.CleanDisplayText(Poll.Nickname),
                    .AvatarUrl = NormalizeImageUrl(Poll.AvatarUrl)
                }
                MusicSessionStore.CaptureCookies(NewSession, _lastWebResponse)
                UpsertSessionCookie(NewSession, "token", NewSession.Token)
                UpsertSessionCookie(NewSession, "userid", NewSession.UserId)
                If Not String.IsNullOrEmpty(_device.Dfid) Then UpsertSessionCookie(NewSession, "dfid", _device.Dfid)
                If String.IsNullOrWhiteSpace(NewSession.Nickname) Then NewSession.Nickname = "酷狗用户 " & NewSession.UserId
                MusicSessionStore.SaveSession(NewSession)
                _session = NewSession
                _jar = _pendingJar
                MusicSessionStore.SetJarCookie(_jar, New Uri("https://gateway.kugou.com/"), "token", NewSession.Token)
                MusicSessionStore.SetJarCookie(_jar, New Uri("https://gateway.kugou.com/"), "userid", NewSession.UserId)
                If Not String.IsNullOrEmpty(_device.Dfid) Then MusicSessionStore.SetJarCookie(_jar, New Uri("https://gateway.kugou.com/"), "dfid", _device.Dfid)
                _pendingJar = Nothing
                _pendingKey = ""
                _lastWebResponse = Nothing
                MarkSuccess("qr-login")
                Return True
            Catch ex As MusicRiskException
                NoteTransportRisk(ex, "qr-login")
                MusicLog.Warn("qr-login", "stopped", ex.PlatformCode)
                Throw
            Catch ex As OperationCanceledException
                Throw
            Catch
                MusicLog.Warn("qr-login", "failed")
                Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "酷狗登录信息保存失败，请重新获取二维码。")
            End Try
        End SyncLock
    End Function

    Private Shared Sub UpsertSessionCookie(Session As KugouSession, Name As String, Value As String)
        If Session Is Nothing OrElse String.IsNullOrEmpty(Name) OrElse String.IsNullOrEmpty(Value) Then Return
        Dim Existing As MusicStoredCookie = Session.Cookies.FirstOrDefault(Function(C) String.Equals(C.Name, Name, StringComparison.Ordinal))
        If Existing IsNot Nothing Then
            Existing.Value = Value
        Else
            Session.Cookies.Add(New MusicStoredCookie With {.Name = Name, .Value = Value, .Domain = ".kugou.com", .Path = "/", .Secure = True, .HttpOnly = True})
        End If
    End Sub

    Public Sub Logout() Implements IMusicProvider.Logout
        SyncLock _sync
            EnsureLoaded()
            _session = Nothing
            _jar = New CookieContainer()
            _pendingJar = Nothing
            _pendingKey = ""
            _riskUntilUtc = DateTime.MinValue
            _riskMessage = ""
            MusicSessionStore.ClearSession()
            MusicLog.Info("logout", "ok")
        End SyncLock
    End Sub

    ''' <summary>
    ''' 会话续期：距上次成功确认超过 6 小时才调用酷狗 token 续期接口。
    ''' 网络失败保留会话；只有平台明确返回过期才清会话；风控只记录停止原因。
    ''' </summary>
    Public Function RenewSessionIfDue(Token As CancellationToken) As Boolean Implements IMusicProvider.RenewSessionIfDue
        SyncLock _sync
            EnsureLoaded()
            If _session Is Nothing Then Throw New MusicRiskException(MusicAvailability.LoginExpired)
            If DateTime.UtcNow - _session.RefreshedAtUtc < TimeSpan.FromHours(RefreshIntervalHours) Then Return False
            ThrowIfRiskPaused()
            Dim Current As KugouSession = _session
            Dim TempKey As String = KugouCrypto.RandomUpperAlnum(16).ToLowerInvariant()
            Dim Derived As String = KugouCrypto.Md5Hex(TempKey, False)
            Dim NowMs As Long = CurrentUnixMs()
            Dim Seconds As Long = NowMs \ 1000
            Dim TokenJson As String = JsonConvert.SerializeObject(Current.Token)
            Dim P3 As String = KugouCrypto.AesCbcEncryptHex("{""clienttime"":" & Seconds.ToString(Globalization.CultureInfo.InvariantCulture) & ",""token"":" & TokenJson & "}", "90b8382a1bb4ccdcf063102053fd75b8", "f063102053fd75b8")
            Dim ParamsCipher As String = KugouCrypto.AesCbcEncryptHex("{}", Derived, Derived.Substring(16))
            Dim Pk As String = KugouCrypto.RsaRawHex(Encoding.ASCII.GetBytes("{""clienttime_ms"":" & NowMs.ToString(Globalization.CultureInfo.InvariantCulture) & ",""key"":""" & TempKey & """}"), KugouCrypto.StandardPublicModulusHex)
            Dim Dfid As String = MusicSessionStore.ReadJarCookie(_jar, New Uri("https://gateway.kugou.com/"), "dfid").IfBlank("-")
            Dim BodyObject As New JObject From {
                {"dfid", Dfid}, {"p3", P3}, {"plat", 1}, {"t1", "0"}, {"t2", "0"},
                {"t3", "MCwwLDAsMCwwLDAsMCwwLDA="}, {"pk", Pk}, {"params", ParamsCipher},
                {"userid", Long.Parse(Current.UserId, Globalization.CultureInfo.InvariantCulture)}, {"clienttime_ms", NowMs}
            }
            Dim Body As String = BodyObject.ToString(Formatting.None)
            Dim Query As New Dictionary(Of String, String) From {
                {"dfid", Dfid}, {"mid", _device.Mid}, {"uuid", "-"}, {"appid", KugouCrypto.StandardAppId},
                {"clientver", KugouCrypto.StandardClientVer}, {"clienttime", Seconds.ToString(Globalization.CultureInfo.InvariantCulture)},
                {"token", Current.Token}, {"userid", Current.UserId}
            }
            Query("signature") = KugouCrypto.SignAndroid(Query, Body)
            Dim Headers As New Dictionary(Of String, String) From {
                {"User-Agent", "Android15-1070-11083-46-0-DiscoveryDRADProtocol-wifi"}, {"dfid", Dfid}, {"mid", _device.Mid},
                {"clienttime", Seconds.ToString(Globalization.CultureInfo.InvariantCulture)}, {"kg-rc", "1"}, {"kg-rec", "1"},
                {"kg-thash", "5d816a0"}, {"kg-rf", "B9EDA08A64250DEFFBCADDEE00F8F25F"}
            }
            Try
                Dim Response As KugouHttpResponse = KugouHttp.Send("https://login.user.kugou.com/v5/login_by_token?" & KugouCrypto.SortedQuery(Query), "POST", Body, _jar, Headers, "application/json; charset=utf-8", KugouHttp.DefaultTimeoutMs, 3 * 1024 * 1024, Token)
                Dim Root As JObject = KugouHttp.JsonFrom(Response, "session-renew")
                InspectRoot(Root, "session-renew", False, Response.StatusCode, False)
                If KugouJson.LongValue(Root, "status") <> 1 Then
                    Throw New MusicRiskException(MusicAvailability.NetworkError, 0, "酷狗会话续期暂时未成功，当前登录仍保留，可稍后手动重试。")
                End If
                Dim Data As JObject = KugouJson.Obj(Root, "data")
                If Data Is Nothing Then Data = New JObject()
                Dim Secured As JToken = Data("secu_params")
                If Secured IsNot Nothing AndAlso Secured.Type = JTokenType.String Then
                    Try
                        Dim Decrypted As String = KugouCrypto.AesCbcDecryptHex(Secured.ToString(), Derived, Derived.Substring(16))
                        Dim Parsed As JToken = JToken.Parse(Decrypted)
                        If TypeOf Parsed Is JObject Then
                            For Each PropertyItem As JProperty In CType(Parsed, JObject).Properties()
                                Data(PropertyItem.Name) = PropertyItem.Value
                            Next
                        End If
                    Catch
                        MusicLog.Warn("session-renew", "secondary-payload-decode-skipped")
                    End Try
                End If
                Dim NewToken As String = KugouJson.Text(Data, "token")
                If Not String.IsNullOrWhiteSpace(NewToken) Then Current.Token = NewToken
                MusicSessionStore.CaptureCookies(Current, Response)
                ReplaceStoredCookie(Current, "token", Current.Token)
                If Not String.IsNullOrWhiteSpace(NewToken) Then ReplaceStoredCookie(Current, "t", NewToken)
                Current.RefreshedAtUtc = DateTime.UtcNow
                MusicSessionStore.SaveSession(Current)
                _session = Current
                _jar = MusicSessionStore.CreateCookieContainer(Current)
                MarkSuccess("session-renew")
                Return True
            Catch ex As MusicRiskException
                NoteTransportRisk(ex, "session-renew")
                Throw
            Catch ex As OperationCanceledException
                Throw
            Catch
                MusicLog.Warn("session-renew", "deferred")
                Throw New MusicRiskException(MusicAvailability.NetworkError, 0, "酷狗会话续期暂时未成功，当前登录仍保留，可稍后手动重试。")
            End Try
        End SyncLock
    End Function

    Private Sub ReplaceStoredCookie(Session As KugouSession, Name As String, Value As String)
        If Session Is Nothing OrElse String.IsNullOrEmpty(Name) Then Return
        Dim Found As Boolean = False
        For Each Entry As MusicStoredCookie In Session.Cookies
            If Entry.Name = Name Then Entry.Value = Value : Found = True
        Next
        If Not Found Then Session.Cookies.Add(New MusicStoredCookie With {.Name = Name, .Value = Value, .Domain = ".kugou.com", .Path = "/", .Secure = True, .HttpOnly = True})
    End Sub

    '=====================================================================
    ' 账号歌单：网页 H5 身份访问 cloudlist，只读，不修改收藏
    '=====================================================================

    Private Function CloudRequest(Path As String, Values As Dictionary(Of String, String), Body As JObject, Token As CancellationToken) As JObject
        If _session Is Nothing Then Throw New MusicRiskException(MusicAvailability.LoginExpired)
        Dim NowMs As Long = CurrentUnixMs()
        Dim Params As New Dictionary(Of String, String) From {
            {"appid", WebLoginAppId}, {"srcappid", WebSourceAppId}, {"clientver", WebClientVer},
            {"clienttime", NowMs.ToString(Globalization.CultureInfo.InvariantCulture)},
            {"dfid", MusicSessionStore.ReadJarCookie(_jar, New Uri("https://gateway.kugou.com/"), "kg_dfid").IfBlank("-")},
            {"mid", MusicSessionStore.ReadJarCookie(_jar, New Uri("https://gateway.kugou.com/"), "kg_mid").IfBlank(_device.Guid)},
            {"uuid", NowMs.ToString(Globalization.CultureInfo.InvariantCulture)},
            {"userid", _session.UserId}, {"token", _session.Token}
        }
        For Each Pair In Values : Params(Pair.Key) = Pair.Value : Next
        Dim BodyText As String = If(Body Is Nothing, "{}", Body.ToString(Formatting.None))
        Params("signature") = KugouCrypto.SignWeb(Params, BodyText, True)
        Dim Headers As New Dictionary(Of String, String) From {
            {"User-Agent", "Mozilla/5.0"}, {"x-router", "cloudlist.service.kugou.com"},
            {"mid", MusicSessionStore.ReadJarCookie(_jar, New Uri("https://gateway.kugou.com/"), "kg_mid").IfBlank(_device.Guid)},
            {"dfid", Params("dfid")}, {"clienttime", Params("clienttime")}
        }
        Dim Response As KugouHttpResponse = KugouHttp.Send("https://gateway.kugou.com" & Path & "?" & KugouCrypto.SortedQuery(Params), "POST", BodyText, _jar, Headers, "application/json; charset=utf-8", KugouHttp.DefaultTimeoutMs, 8 * 1024 * 1024, Token)
        Dim Root As JObject = KugouHttp.JsonFrom(Response, "library")
        InspectRoot(Root, "library", True, Response.StatusCode)
        Dim Data As JObject = KugouJson.Obj(Root, "data")
        If Data Is Nothing Then Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "酷狗没有返回完整歌单数据，请稍后手动重试。")
        Return Data
    End Function

    Public Function RefreshLibrary(Token As CancellationToken) As MusicLibrarySnapshot Implements IMusicProvider.RefreshLibrary
        SyncLock _sync
            EnsureLoaded()
            If _session Is Nothing Then Throw New MusicRiskException(MusicAvailability.LoginExpired, 0, "尚未登录酷狗音乐，请先点击「扫码登录并播放」，再用酷狗音乐 App 确认。")
            ThrowIfRiskPaused()
            Try
                EnsureDeviceRegistered(Token)
                Dim Playlists As New List(Of MusicPlaylist)
                Dim Seen As New HashSet(Of String)(StringComparer.Ordinal)
                For Page = 1 To 200
                    Token.ThrowIfCancellationRequested()
                    Dim Body As New JObject From {
                        {"userid", Long.Parse(_session.UserId, Globalization.CultureInfo.InvariantCulture)}, {"token", _session.Token},
                        {"total_ver", 979}, {"type", 2}, {"page", Page}, {"pagesize", 50}
                    }
                    Dim Root As JObject = StandardJson("https://gateway.kugou.com/v7/get_all_list",
                        New Dictionary(Of String, String) From {{"plat", "1"}, {"userid", _session.UserId}, {"token", _session.Token}},
                        Body, _jar, "cloudlist.service.kugou.com", "library", Token)
                    Dim Data As JObject = KugouJson.Obj(Root, "data")
                    If Data Is Nothing Then Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "酷狗没有返回完整歌单数据，请稍后手动重试。")
                    Dim Rows As JArray = KugouJson.Arr(Data, "info")
                    Dim Added As Integer = 0
                    For Each Item As JToken In Rows
                        If Not TypeOf Item Is JObject Then Continue For
                        Dim Row As JObject = CType(Item, JObject)
                        If KugouJson.LongValue(Row, "is_del") = 1 Then Continue For
                        Dim NativeId As Long = KugouJson.LongValue(Row, "listid")
                        If NativeId <= 0 Then Continue For
                        Dim StableId As String = "kugou:" & _session.UserId & ":" & NativeId.ToString(Globalization.CultureInfo.InvariantCulture)
                        Dim IsLiked As Boolean = KugouJson.LongValue(Row, "is_def") = 2
                        Dim IsOwned As Boolean = KugouJson.LongValue(Row, "type") = 0
                        Dim Entry As New MusicPlaylist With {
                            .Id = StableId, .NativeId = NativeId, .OwnerId = _session.UserId,
                            .Name = CleanSourceText(KugouJson.Text(Row, "name")).IfBlank("未命名歌单"),
                            .CoverUrl = NormalizeImageUrl(KugouJson.Text(Row, "pic")),
                            .TrackCount = Math.Max(0, CInt(Math.Min(Integer.MaxValue, KugouJson.LongValue(Row, "count")))),
                            .IsLiked = IsLiked, .IsOwned = IsOwned, .IsCollected = Not IsOwned,
                            .Kind = If(IsLiked, "liked", If(IsOwned, "owned", "collected"))
                        }
                        If Seen.Add(StableId) Then Playlists.Add(Entry) : Added += 1
                    Next
                    Dim Total As Long = KugouJson.LongValue(Data, "list_count") + KugouJson.LongValue(Data, "collect_count")
                    If Rows.Count = 0 OrElse (Total > 0 AndAlso Seen.Count >= Total) OrElse (Total <= 0 AndAlso Rows.Count < 50) Then Exit For
                    If Added = 0 Then Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "酷狗歌单分页重复，已停止刷新；上次缓存仍保留。")
                Next
                Playlists = Playlists.OrderBy(Function(P) If(P.IsLiked, 0, If(P.IsOwned, 1, 2))).ToList()
                Dim Snapshot As New MusicLibrarySnapshot With {.Platform = MusicPlatformKind.Kugou, .AccountId = _session.UserId, .UpdatedAtUtc = DateTime.UtcNow}
                For Each Entry As MusicPlaylist In Playlists
                    Token.ThrowIfCancellationRequested()
                    Snapshot.TracksByPlaylist(Entry.Id) = FetchPlaylistTracks(Entry, Token)
                    Entry.TrackCount = Snapshot.TracksByPlaylist(Entry.Id).Count
                    Snapshot.Playlists.Add(Entry)
                Next
                MusicSessionStore.SaveLibrary(Snapshot)
                MarkSuccess("library-refresh")
                Return Snapshot
            Catch ex As MusicRiskException
                NoteTransportRisk(ex, "library-refresh")
                Throw
            Catch ex As OperationCanceledException
                Throw
            Catch
                MusicLog.Warn("library-refresh", "failed")
                Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "酷狗歌单刷新失败；如已有缓存会继续显示。")
            End Try
        End SyncLock
    End Function

    Private Function FetchPlaylistTracks(Entry As MusicPlaylist, Token As CancellationToken) As List(Of MusicTrack)
        Dim Output As New Dictionary(Of String, MusicTrack)(StringComparer.Ordinal)
        Dim SortValues As New Dictionary(Of String, Long)(StringComparer.Ordinal)
        Dim HasSort As Boolean = True
        Dim Consumed As Long = 0
        Const PageSize As Integer = 100
        For Page = 1 To 200
            Token.ThrowIfCancellationRequested()
            Dim Body As New JObject From {
                {"listid", Entry.NativeId}, {"userid", _session.UserId}, {"type", 0}, {"page", Page}, {"pagesize", PageSize},
                {"area_code", 1}, {"allplatform", 1}, {"show_cover", 1}, {"token", _session.Token}
            }
            Dim Root As JObject = StandardJson("https://gateway.kugou.com/v4/get_list_all_file_v3", Nothing, Body, _jar, "cloudlist.service.kugou.com", "library-tracks", Token)
            Dim Data As JObject = KugouJson.Obj(Root, "data")
            If Data Is Nothing Then Exit For
            Dim Rows As JArray = KugouJson.Arr(Data, "info")
            If Rows.Count = 0 Then Exit For
            For Each Item As JToken In Rows
                If Not TypeOf Item Is JObject Then Continue For
                Dim Row As JObject = CType(Item, JObject)
                Dim Track As MusicTrack = ParseTrack(Row)
                If Track Is Nothing Then Continue For
                If Not Output.ContainsKey(Track.Id) Then
                    Output(Track.Id) = Track
                    Dim SortToken As JToken = Row("sort")
                    Dim SortNumber As Long
                    If SortToken IsNot Nothing AndAlso Long.TryParse(SortToken.ToString(), SortNumber) Then SortValues(Track.Id) = SortNumber Else HasSort = False
                End If
            Next
            Consumed += Rows.Count
            Dim Total As Long = KugouJson.LongValue(Data, "count")
            If (Total > 0 AndAlso Consumed >= Total) OrElse (Total <= 0 AndAlso Rows.Count < PageSize) Then Exit For
        Next
        ' 云歌单服务按收藏时间从早到晚返回，App 与「我喜欢」按最新在前；sort 齐全时以 App 排序为准。
        Dim Ordered As IEnumerable(Of MusicTrack) = Output.Values.Reverse()
        If HasSort AndAlso SortValues.Count = Output.Count AndAlso Output.Count > 0 Then Ordered = Output.Values.OrderBy(Function(T) SortValues(T.Id))
        Return Ordered.ToList()
    End Function

    '=====================================================================
    ' 关键词搜索：公开只读接口，无需登录；同样受共享风控暂停控制
    '=====================================================================

    Public Function Search(Keyword As String, Page As Integer, Token As CancellationToken) As MusicSearchPage Implements IMusicProvider.Search
        SyncLock _sync
            ThrowIfRiskPaused()
            Keyword = If(Keyword, "").Trim()
            If Keyword.Length = 0 Then Return New MusicSearchPage With {.Query = Keyword, .Page = 1}
            If Keyword.Length > 100 Then Keyword = Keyword.Substring(0, 100)
            If Page < 1 Then Page = 1
            If Page > 100 Then Page = 100
            Dim Values As New Dictionary(Of String, String) From {
                {"format", "json"}, {"page", Page.ToString(Globalization.CultureInfo.InvariantCulture)}, {"pagesize", "40"},
                {"showtype", "1"}, {"keyword", Keyword}
            }
            Try
                Dim Headers As New Dictionary(Of String, String) From {{"Referer", "https://m.kugou.com/"}}
                Dim Response As KugouHttpResponse = KugouHttp.Send("https://msearchretry.kugou.com/api/v3/search/song?" & KugouCrypto.SortedQuery(Values), "GET", Nothing, Nothing, Headers, "application/json", KugouHttp.DefaultTimeoutMs, 5 * 1024 * 1024, Token)
                Dim Root As JObject = KugouHttp.JsonFrom(Response, "search")
                InspectRoot(Root, "search", True, Response.StatusCode)
                If KugouJson.LongValue(Root, "status") <> 1 Then Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "酷狗搜索暂时不可用，请稍后手动重试。")
                Dim Data As JObject = KugouJson.Obj(Root, "data")
                Dim Rows As JArray = KugouJson.Arr(Data, "info")
                Dim Results As New List(Of MusicTrack)
                Dim Seen As New HashSet(Of String)(StringComparer.Ordinal)
                For Each Item As JToken In Rows
                    If Not TypeOf Item Is JObject Then Continue For
                    Dim Track As MusicTrack = ParseTrack(CType(Item, JObject))
                    If Track IsNot Nothing AndAlso Seen.Add(Track.Id) Then Results.Add(Track)
                Next
                Dim Total As Integer = Math.Max(0, CInt(Math.Min(Integer.MaxValue, KugouJson.LongValue(Data, "total"))))
                Dim HasMore As Boolean = Rows.Count > 0 AndAlso ((Total > 0 AndAlso Page * Rows.Count < Total) OrElse (Total <= 0 AndAlso Rows.Count >= 30))
                MarkSuccess("search")
                Return New MusicSearchPage With {.Query = Keyword, .Page = Page, .Tracks = Results, .HasMore = HasMore, .Total = Total}
            Catch ex As MusicRiskException
                NoteTransportRisk(ex, "search")
                Throw
            Catch ex As OperationCanceledException
                Throw
            Catch
                MusicLog.Warn("search", "failed")
                Throw New MusicRiskException(MusicAvailability.Unavailable, 0, "酷狗搜索暂时不可用，请稍后手动重试。")
            End Try
        End SyncLock
    End Function

    Public Function ParseTrackForDiagnostics(Song As JObject) As MusicTrack
        Return ParseTrack(Song)
    End Function

    Private Function ParseTrack(Song As JObject) As MusicTrack
        If Song Is Nothing Then Return Nothing
        Dim Audio As JObject = KugouJson.Obj(Song, "audio_info")
        Dim AlbumInfo As JObject = KugouJson.Obj(Song, "album_info")
        If AlbumInfo Is Nothing Then AlbumInfo = KugouJson.Obj(Song, "albumInfo")
        If AlbumInfo Is Nothing Then AlbumInfo = New JObject()
        Dim Hash As String = KugouJson.Text(Song, "hash", "Hash", "filehash", "FileHash", "fileHash", "audio_hash", "audioHash")
        If String.IsNullOrEmpty(Hash) AndAlso Audio IsNot Nothing Then Hash = KugouJson.Text(Audio, "hash_128", "hash")
        Hash = Hash.Trim().ToUpperInvariant()
        If Not Regex.IsMatch(Hash, "^[A-F0-9]{32}$") Then Return Nothing
        Dim Filename As String = KugouJson.Text(Song, "filename", "FileName", "name")
        Dim Title As String = KugouJson.Text(Song, "songname", "SongName", "songName", "audio_name")
        If String.IsNullOrWhiteSpace(Title) Then Title = If(Filename.Contains(" - "), Filename.Substring(Filename.IndexOf(" - ", StringComparison.Ordinal) + 3), Filename)
        Dim Artists As New List(Of String)
        Dim SingerInfo As JArray = KugouJson.Arr(Song, "singerinfo")
        For Each Item As JToken In SingerInfo
            If TypeOf Item Is JObject Then
                Dim Name As String = CleanSourceText(KugouJson.Text(CType(Item, JObject), "name"))
                If Not String.IsNullOrWhiteSpace(Name) Then Artists.Add(Name)
            End If
        Next
        If Artists.Count = 0 Then
            For Each Item As JToken In KugouJson.Arr(Song, "authors")
                If TypeOf Item Is JObject Then
                    Dim Name As String = CleanSourceText(KugouJson.Text(CType(Item, JObject), "author_name"))
                    If Not String.IsNullOrWhiteSpace(Name) Then Artists.Add(Name)
                End If
            Next
        End If
        If Artists.Count = 0 Then
            Dim Singer As String = KugouJson.Text(Song, "singername")
            If String.IsNullOrWhiteSpace(Singer) AndAlso Filename.Contains(" - ") Then Singer = Filename.Substring(0, Filename.IndexOf(" - ", StringComparison.Ordinal))
            If Not String.IsNullOrWhiteSpace(Singer) Then
                For Each Name As String In Regex.Split(Singer, "[、,/]")
                    If Not String.IsNullOrWhiteSpace(Name) Then Artists.Add(CleanSourceText(Name))
                Next
            End If
        End If
        Dim Ms As Long = KugouJson.LongValue(Song, "timelen", "timeLen")
        If Ms <= 0 Then
            Dim Seconds As Long = KugouJson.LongValue(Song, "time_length")
            If Seconds > 0 Then Ms = Seconds * 1000 Else Ms = KugouJson.LongValue(Song, "duration") * 1000
        End If
        Dim CoverRaw As String = KugouJson.Text(Song, "imgurl", "album_sizable_cover", "sizable_cover")
        If String.IsNullOrWhiteSpace(CoverRaw) AndAlso KugouJson.Obj(Song, "trans_param") IsNot Nothing Then CoverRaw = KugouJson.Text(KugouJson.Obj(Song, "trans_param"), "union_cover")
        Dim AlbumName As String = KugouJson.Text(Song, "album_name", "albumName", "AlbumName")
        If String.IsNullOrWhiteSpace(AlbumName) Then AlbumName = KugouJson.Text(AlbumInfo, "album_name", "albumName")
        Dim AlbumId As String = KugouJson.Text(Song, "album_id", "albumId", "AlbumID")
        If String.IsNullOrWhiteSpace(AlbumId) Then AlbumId = KugouJson.Text(AlbumInfo, "album_id", "albumId")
        Dim AlbumAudioId As String = KugouJson.Text(Song, "album_audio_id", "albumAudioId")
        Dim BaseObject As JObject = KugouJson.Obj(Song, "base")
        If String.IsNullOrWhiteSpace(AlbumAudioId) AndAlso BaseObject IsNot Nothing Then AlbumAudioId = KugouJson.Text(BaseObject, "album_audio_id")
        Return New MusicTrack With {
            .Platform = MusicPlatformKind.Kugou, .Id = Hash, .MediaHash = Hash,
            .Title = CleanSourceText(Title).IfBlank("未知歌曲"), .Artists = Artists,
            .Album = CleanSourceText(AlbumName), .CoverUrl = NormalizeImageUrl(CoverRaw),
            .DurationMs = Math.Max(0, Ms), .AlbumId = AlbumId, .AlbumAudioId = AlbumAudioId,
            .Availability = MusicAvailability.Unknown, .StatusText = "待取址"
        }
    End Function

    '=====================================================================
    ' 标准 MP3 取址：先 App 128k 档，再网页兼容接口；只解析普通 CDN 音频
    '=====================================================================

    Public Function ResolveStream(Track As MusicTrack, Token As CancellationToken) As MusicStreamResolution Implements IMusicProvider.ResolveStream
        SyncLock _sync
            EnsureLoaded()
            If Track Is Nothing OrElse Track.Platform <> MusicPlatformKind.Kugou OrElse Not Regex.IsMatch(Track.Id, "^[A-F0-9]{32}$") Then
                Return New MusicStreamResolution With {.TrackId = If(Track Is Nothing, "", Track.Id), .Availability = MusicAvailability.Unavailable, .StatusText = "无效的酷狗歌曲标识"}
            End If
            If _session Is Nothing Then Throw New MusicRiskException(MusicAvailability.LoginExpired, 0, "尚未登录酷狗音乐，请先点击「扫码登录并播放」，再用酷狗音乐 App 确认。")
            ThrowIfRiskPaused()
            Token.ThrowIfCancellationRequested()
            EnsureDeviceRegistered(Token)
            Return TryResolveFromApp(Track, Token)
        End SyncLock
    End Function

    Private Function TryResolveFromApp(Track As MusicTrack, Token As CancellationToken) As MusicStreamResolution
        Dim NowSeconds As Long = CurrentUnixMs() \ 1000
        Dim Dfid As String = _device.Dfid
        Dim Hash As String = Track.Id.ToLowerInvariant()
        Dim Params As Dictionary(Of String, String) = StandardBaseValues()
        Params("clientver") = StandardTrackerVer
        Params("hash") = Hash
        Params("album_id") = If(Track.AlbumId, "").IfBlank("0")
        Params("album_audio_id") = If(Track.AlbumAudioId, "").IfBlank("0")
        Params("area_code") = "1"
        Params("ssa_flag") = "is_fromtrack"
        Params("version") = StandardTrackerVer
        Params("page_id") = "151369488"
        Params("ppage_id") = "463467626,350369493,788954147"
        Params("behavior") = "play"
        Params("pid") = "2"
        Params("cmd") = "26"
        Params("pidversion") = "3001"
        Params("IsFreePart") = "0"
        Params("cdnBackup") = "1"
        Params("module") = ""
        Params("quality") = "128"
        Params("key") = KugouCrypto.Md5Hex(Hash & StandardKeySalt & "1005" & _device.Mid & _session.UserId, False)
        ' /v5/url 仍校验标准版 Android 网关签名；缺少 signature 时平台返回 20006。
        Params("signature") = KugouCrypto.SignAndroid(Params, "")
        Dim Headers As Dictionary(Of String, String) = StandardHeaders(Params, "trackercdn.kugou.com")
        Try
            Dim Response As KugouHttpResponse = KugouHttp.Send("https://gateway.kugou.com/v5/url?" & KugouCrypto.SortedQuery(Params), "GET", Nothing, _jar, Headers, "application/json", KugouHttp.DefaultTimeoutMs, 4 * 1024 * 1024, Token)
            Dim Root As JObject = KugouHttp.JsonFrom(Response, "playback")
            InspectRoot(Root, "playback", True, Response.StatusCode)
            Return ExtractStream(Root, Track, "app")
        Catch ex As MusicRiskException
            NoteTransportRisk(ex, "playback-app")
            If ex.Kind = MusicAvailability.NetworkError Then
                MusicLog.Warn("playback-app", "network")
                Return New MusicStreamResolution With {.TrackId = Track.Id, .Availability = MusicAvailability.NetworkError, .StatusText = "获取播放地址时网络异常"}
            End If
            Throw
        End Try
    End Function

    Private Function TryResolveFromWeb(Track As MusicTrack, Token As CancellationToken) As MusicStreamResolution
        Try
            Dim NowMs As Long = CurrentUnixMs()
            Dim Values As Dictionary(Of String, String) = BaseWebValues(_device, NowMs)
            Values("hash") = Track.Id
            Values("album_id") = If(Track.AlbumId, "")
            Values("platid") = "4"
            Values("userid") = _session.UserId
            Values("token") = _session.Token
            Values("dfid") = MusicSessionStore.ReadJarCookie(_jar, New Uri("https://wwwapi.kugou.com/"), "kg_dfid").IfBlank("-")
            Dim Root As JObject = SignedWebGet("https://wwwapi.kugou.com/play/songinfo", Values, _jar, _device, "playback-web", Token)
            InspectRoot(Root, "playback-web", False)
            Dim Result As MusicStreamResolution = ExtractStream(Root, Track, "web")
            If Result.Availability = MusicAvailability.Playable OrElse Result.Availability = MusicAvailability.TrialOnly OrElse Result.Availability = MusicAvailability.FormatUnsupported Then Return Result
            Return Result
        Catch ex As MusicRiskException
            NoteTransportRisk(ex, "playback-web")
            If ex.Kind = MusicAvailability.NetworkError Then
                MusicLog.Warn("playback-web", "network")
                Return New MusicStreamResolution With {.TrackId = Track.Id, .Availability = MusicAvailability.NetworkError, .StatusText = "备用取址网络异常"}
            End If
            Throw
        End Try
    End Function

    Private Function ExtractStream(Root As JObject, Track As MusicTrack, Source As String) As MusicStreamResolution
        Dim Data As JObject = KugouJson.Obj(Root, "data")
        If Data Is Nothing Then Data = Root
        Dim StatusRoot As Long = KugouJson.LongValue(Root, "status")
        Dim StatusData As Long = KugouJson.LongValue(Data, "status")
        If StatusRoot <> 1 AndAlso StatusData <> 1 Then
            Return New MusicStreamResolution With {.TrackId = Track.Id, .Availability = MusicAvailability.Unavailable, .StatusText = "暂无可用标准 MP3（可能受会员或版权限制）"}
        End If
        Dim Format As String = KugouJson.Text(Data, "extName", "extname").ToLowerInvariant()
        If Not String.IsNullOrEmpty(Format) AndAlso Format <> "mp3" Then
            Return New MusicStreamResolution With {.TrackId = Track.Id, .Availability = MusicAvailability.FormatUnsupported, .Format = Format, .StatusText = "酷狗只返回了 " & Format.ToUpperInvariant() & "，首版仅播放标准 MP3"}
        End If
        Dim Candidates As New List(Of String)
        For Each KeyName As String In {"play_url", "url", "backup_url"}
            Dim Raw As JToken = Data(KeyName)
            If Raw Is Nothing Then Continue For
            If TypeOf Raw Is JArray Then
                For Each Entry As JToken In CType(Raw, JArray)
                    If Entry.Type = JTokenType.String Then AddCandidateUrls(Candidates, Entry.ToString())
                Next
            ElseIf Raw.Type = JTokenType.String Then
                AddCandidateUrls(Candidates, Raw.ToString())
            End If
        Next
        If Candidates.Count = 0 Then
            Return New MusicStreamResolution With {.TrackId = Track.Id, .Availability = MusicAvailability.NoEntitlement, .Format = Format, .StatusText = "暂无可用的完整标准 MP3（可能受会员、版权、地区或设备限制）"}
        End If
        Dim LengthMs As Long = KugouJson.LongValue(Data, "timelength")
        If LengthMs <= 0 Then LengthMs = KugouJson.LongValue(Data, "timeLength") * 1000
        Dim IsTrial As Boolean = LengthMs > 0 AndAlso Track.DurationMs > 5000 AndAlso LengthMs < Track.DurationMs - 5000
        If IsTrial Then
            Return New MusicStreamResolution With {.TrackId = Track.Id, .Availability = MusicAvailability.TrialOnly, .Format = "mp3", .IsTrial = True, .StatusText = "仅返回试听片段，已跳过"}
        End If
        MusicLog.Info("playback-" & Source, "resolved-mp3", LengthMs)
        Return New MusicStreamResolution With {.TrackId = Track.Id, .Availability = MusicAvailability.Playable, .Format = "mp3", .StreamUrl = Candidates(0), .StatusText = "可播放", .IsTrial = False}
    End Function

    Private Sub AddCandidateUrls(Output As List(Of String), Raw As String)
        If String.IsNullOrWhiteSpace(Raw) Then Return
        For Each Part As String In Regex.Split(Raw, ",\s*(?=https?://)")
            Dim Url As String = Part.Trim()
            If Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) Then Url = "https://" & Url.Substring(7)
            If Not Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) Then Continue For
            If Not Output.Contains(Url) Then Output.Add(Url)
        Next
    End Sub

    Private Shared Function NormalizeImageUrl(Raw As String) As String
        If String.IsNullOrWhiteSpace(Raw) Then Return ""
        Dim Value As String = Raw.Replace("{size}", "300").Trim()
        If Value.StartsWith("//") Then Value = "https:" & Value
        If Value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) Then Value = "https://" & Value.Substring(7)
        Dim Parsed As Uri = Nothing
        If Uri.TryCreate(Value, UriKind.Absolute, Parsed) AndAlso Parsed.Scheme = Uri.UriSchemeHttps AndAlso String.IsNullOrEmpty(Parsed.UserInfo) Then Return Value
        Return ""
    End Function

    Private Shared Function CleanSourceText(Value As String) As String
        If String.IsNullOrWhiteSpace(Value) Then Return ""
        Dim Plain As String = WebUtility.HtmlDecode(Value)
        Plain = Regex.Replace(Plain, "<[^>]+>", "")
        Return Plain.Replace(ChrW(0), "").Trim()
    End Function

    Private Shared Function CurrentUnixMs() As Long
        Return CLng((DateTime.UtcNow - New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds)
    End Function
End Class

''' <summary>VB 没有空合并字符串空值判断的内置扩展，集中提供无副作用的小工具。</summary>
Public Module MusicStringExtensions
    <Runtime.CompilerServices.Extension>
    Public Function IfBlank(Value As String, Fallback As String) As String
        If String.IsNullOrWhiteSpace(Value) Then Return Fallback
        Return Value
    End Function
End Module
