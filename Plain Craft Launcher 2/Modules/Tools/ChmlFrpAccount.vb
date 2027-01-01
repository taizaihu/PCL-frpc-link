Imports System.Net
Imports System.Text
Imports System.Security.Cryptography

''' <summary>
''' ChmlFrp 账号：官方 OAuth 2.0 设备授权 + Bearer 用户信息 + 本机 DPAPI 加密保存。
''' 流程参照官方开源 ChmlFrp Launcher：在浏览器登录并确认授权后，客户端轮询换取令牌，
''' 自动取得用户名（以及供 frpc 使用的 user 令牌），无需手工粘贴任何令牌。
''' </summary>
Public NotInheritable Class ChmlFrpAccount

    ' 与官方开源 ChmlFrp Launcher 相同的公共 OAuth 客户端（无 client_secret）
    Public Const OAuthIssuer As String = "https://account-api.qzhua.net"
    Public Const OAuthClientId As String = "019d4334b34972ca9fd41513e5703dfd"
    Public Const OAuthScope As String = "profile offline_access chmlfrp_api"
    Public Const ApiBase As String = "https://cf-v2.uapis.cn"
    Public Const HomeUrl As String = "https://www.chmlfrp.net/"

    Private Const RequestTimeoutMs As Integer = 10000

    Private Sub New()
    End Sub

    Public NotInheritable Class DeviceAuthorization
        Public Property Ok As Boolean
        Public Property DeviceCode As String = ""
        Public Property UserCode As String = ""
        Public Property VerificationUri As String = ""
        Public Property VerificationUriComplete As String = ""
        Public Property ExpiresIn As Integer = 300
        Public Property Interval As Integer = 3
        Public Property ErrorCode As String = ""
        Public Property ErrorMessage As String = ""
    End Class

    Public NotInheritable Class TokenResult
        Public Property Ok As Boolean
        Public Property AccessToken As String = ""
        Public Property RefreshToken As String = ""
        Public Property ExpiresIn As Integer = 0
        Public Property TokenType As String = "Bearer"
        Public Property ErrorCode As String = ""
        Public Property ErrorMessage As String = ""
    End Class

    Public NotInheritable Class ProfileResult
        Public Property Ok As Boolean
        Public Property Username As String = ""
        Public Property LegacyUserToken As String = ""
        Public Property Unauthorized As Boolean
        Public Property NetworkError As Boolean
        Public Property ErrorMessage As String = ""
    End Class

    ''' <summary>仅保存在本机 DPAPI 加密文件中的会话；不写入日志、配置明文或界面。</summary>
    Public NotInheritable Class OAuthSession
        Public Property AccessToken As String = ""
        Public Property RefreshToken As String = ""
        Public Property ExpiresAtUnixMs As Long = 0
        Public Property Username As String = ""
        Public Property LegacyUserToken As String = ""
        Public Property AutoTunnelId As Integer = 0
        Public Property AutoTunnelName As String = ""
    End Class

    Public NotInheritable Class SessionSyncResult
        Public Property Ok As Boolean
        Public Property Session As OAuthSession = Nothing
        Public Property NetworkError As Boolean
        Public Property Unauthorized As Boolean
        Public Property ErrorMessage As String = ""
    End Class

    ''' <summary>官方 /tunnel 返回的隧道条目中，当前 frpc 适配层实际需要的字段。</summary>
    Public NotInheritable Class TunnelInfo
        Public Property Id As Integer
        Public Property Name As String = ""
        Public Property Type As String = ""
        Public Property LocalIp As String = "127.0.0.1"
        Public Property LocalPort As Integer
        Public Property RemotePort As Integer
        Public Property NodeName As String = ""
        Public Property NodeIp As String = ""
        Public Property ServerPort As Integer
        Public Property NodeToken As String = ""
        Public Property NodeState As String = ""
        Public Property State As String = ""

        ''' <summary>官方 state 字段：字符串形式的布尔值（true/false），表示隧道当前是否开启。</summary>
        Public ReadOnly Property IsEnabled As Boolean
            Get
                Dim Value As String = If(State, "").Trim().ToLowerInvariant()
                Return Value = "true" OrElse Value = "1" OrElse Value = "yes" OrElse Value = "on" OrElse Value = "enabled" OrElse Value = "online"
            End Get
        End Property

        ''' <summary>仅 TCP、地址与端口完整、且符合当前 LinkConfig/frpc 适配层的隧道可用于自动填入。</summary>
        Public ReadOnly Property IsUsable As Boolean
            Get
                If Not String.Equals(Type, "tcp", StringComparison.OrdinalIgnoreCase) Then Return False
                If RemotePort < 1 OrElse RemotePort > 65535 OrElse ServerPort < 1 OrElse ServerPort > 65535 Then Return False
                If String.IsNullOrWhiteSpace(Name) OrElse String.IsNullOrWhiteSpace(NodeIp) OrElse String.IsNullOrWhiteSpace(NodeToken) Then Return False
                If NodeIp.Trim().Contains(" "c) OrElse NodeIp.Contains(":"c) Then Return False
                Return True
            End Get
        End Property
    End Class

    Public NotInheritable Class TunnelListResult
        Public Property Ok As Boolean
        Public Property Tunnels As New List(Of TunnelInfo)
        Public Property Unauthorized As Boolean
        Public Property NetworkError As Boolean
        Public Property ErrorMessage As String = ""
    End Class

    Private NotInheritable Class HttpTextResponse
        Public Property StatusCode As Integer = 0
        Public Property Body As String = ""
        Public Property NetworkError As Boolean
    End Class

    Public Shared Function NowUnixMs() As Long
        Return CLng((DateTime.UtcNow - New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds)
    End Function

    ''' <summary>
    ''' 申请设备授权。返回的 verification_uri_complete 会直接带上设备码，浏览器打开后登录并确认即可。
    ''' </summary>
    Public Shared Function CreateDeviceAuthorization(Optional Issuer As String = Nothing) As DeviceAuthorization
        Dim Result As New DeviceAuthorization With {.ErrorMessage = "申请 ChmlFrp 登录失败，请稍后重试。"}
        Dim BaseUrl As String = If(String.IsNullOrWhiteSpace(Issuer), OAuthIssuer, Issuer).TrimEnd("/"c)
        Dim Fields As New Dictionary(Of String, String) From {
            {"client_id", OAuthClientId},
            {"scope", OAuthScope}
        }
        Dim Response As HttpTextResponse = HttpPostForm(BaseUrl & "/oauth2/device_authorization", Fields)
        If Response.NetworkError Then
            Result.ErrorCode = "network_error"
            Result.ErrorMessage = "无法连接 ChmlFrp 账户服务，请检查网络后重试。"
            Return Result
        End If
        Try
            Dim Root As JObject = JObject.Parse(Response.Body)
            Dim DeviceCode As String = JsonString(Root, "device_code").Trim()
            Dim Verification As String = JsonString(Root, "verification_uri").Trim()
            If Response.StatusCode >= 200 AndAlso Response.StatusCode < 300 AndAlso DeviceCode.Length > 0 AndAlso Verification.Length > 0 Then
                Result.Ok = True
                Result.DeviceCode = DeviceCode
                Result.UserCode = JsonString(Root, "user_code").Trim()
                Result.VerificationUri = Verification
                Dim Complete As String = JsonString(Root, "verification_uri_complete").Trim()
                Result.VerificationUriComplete = If(Complete.Length > 0, Complete, Verification)
                Dim Expires As Integer
                If Not Integer.TryParse(JsonString(Root, "expires_in"), Expires) OrElse Expires <= 0 Then Expires = 300
                If Expires > 1800 Then Expires = 1800
                Result.ExpiresIn = Expires
                Dim Interval As Integer
                If Not Integer.TryParse(JsonString(Root, "interval"), Interval) OrElse Interval <= 0 Then Interval = 3
                If Interval < 2 Then Interval = 2
                If Interval > 60 Then Interval = 60
                Result.Interval = Interval
                Result.ErrorMessage = ""
            Else
                Result.ErrorCode = JsonString(Root, "error").Trim().ToLowerInvariant()
                Result.ErrorMessage = FriendlyOAuthError(Root, "申请 ChmlFrp 登录失败，请稍后重试。")
            End If
        Catch ex As Exception
            Result.ErrorCode = "invalid_response"
        End Try
        Return Result
    End Function

    ''' <summary>轮询一次设备令牌。authorization_pending / slow_down 由调用方继续等待。</summary>
    Public Shared Function PollDeviceToken(DeviceCode As String, Optional Issuer As String = Nothing) As TokenResult
        Dim Failed As New TokenResult With {.ErrorCode = "invalid_request"}
        If String.IsNullOrWhiteSpace(DeviceCode) Then Return Failed
        Dim BaseUrl As String = If(String.IsNullOrWhiteSpace(Issuer), OAuthIssuer, Issuer).TrimEnd("/"c)
        Dim Fields As New Dictionary(Of String, String) From {
            {"grant_type", "urn:ietf:params:oauth:grant-type:device_code"},
            {"device_code", DeviceCode},
            {"client_id", OAuthClientId}
        }
        Return ParseTokenResponse(HttpPostForm(BaseUrl & "/oauth2/token", Fields))
    End Function

    ''' <summary>用刷新令牌换取新的访问令牌。</summary>
    Public Shared Function RefreshAccessToken(RefreshToken As String, Optional Issuer As String = Nothing) As TokenResult
        Dim Failed As New TokenResult With {.ErrorCode = "invalid_request"}
        If String.IsNullOrWhiteSpace(RefreshToken) Then Return Failed
        Dim BaseUrl As String = If(String.IsNullOrWhiteSpace(Issuer), OAuthIssuer, Issuer).TrimEnd("/"c)
        Dim Fields As New Dictionary(Of String, String) From {
            {"grant_type", "refresh_token"},
            {"refresh_token", RefreshToken},
            {"client_id", OAuthClientId}
        }
        Return ParseTokenResponse(HttpPostForm(BaseUrl & "/oauth2/token", Fields))
    End Function

    ''' <summary>
    ''' 用 OAuth Bearer 访问令牌读取当前用户资料，只保留 username 与供 frpc 使用的 user 令牌。
    ''' </summary>
    Public Shared Function FetchProfile(AccessToken As String, Optional ApiBaseUrl As String = Nothing) As ProfileResult
        Dim Failed As New ProfileResult With {.ErrorMessage = "获取 ChmlFrp 用户信息失败。"}
        If String.IsNullOrWhiteSpace(AccessToken) Then
            Failed.Unauthorized = True
            Return Failed
        End If
        Dim BaseUrl As String = If(String.IsNullOrWhiteSpace(ApiBaseUrl), ApiBase, ApiBaseUrl).TrimEnd("/"c)
        Dim Response As HttpTextResponse = HttpGetWithBearer(BaseUrl & "/userinfo", AccessToken.Trim())
        If Response.NetworkError Then
            Failed.NetworkError = True
            Failed.ErrorMessage = "暂时无法连接 ChmlFrp 获取用户信息，请稍后重试。"
            Return Failed
        End If
        If Response.StatusCode = 401 OrElse Response.StatusCode = 403 Then
            Failed.Unauthorized = True
            Return Failed
        End If
        Try
            Dim Root As JObject = JObject.Parse(Response.Body)
            Dim Code As Integer = 0
            Integer.TryParse(JsonString(Root, "code"), Code)
            If Code = 401 OrElse Code = 403 Then
                Failed.Unauthorized = True
                Return Failed
            End If
            Dim Data As JObject = TryCast(Root("data"), JObject)
            If Code = 200 AndAlso Data IsNot Nothing Then
                Dim Name As String = SanitizeUsername(JsonString(Data, "username"))
                If Name.Length = 0 Then Return Failed
                Failed.Ok = True
                Failed.Username = Name
                Failed.LegacyUserToken = JsonString(Data, "usertoken").Trim()
                Failed.ErrorMessage = ""
                Return Failed
            End If
            Failed.ErrorMessage = "ChmlFrp 返回了无效的用户信息。"
        Catch ex As Exception
            Failed.ErrorMessage = "ChmlFrp 返回的用户信息无法解析。"
        End Try
        Return Failed
    End Function

    ''' <summary>
    ''' 读取当前 ChmlFrp 账号的隧道列表（官方 GET /tunnel，Bearer OAuth 访问令牌）。
    ''' </summary>
    Public Shared Function FetchTunnels(AccessToken As String, Optional ApiBaseUrl As String = Nothing) As TunnelListResult
        Dim Result As New TunnelListResult With {.ErrorMessage = "读取 ChmlFrp 隧道列表失败。"}
        If String.IsNullOrWhiteSpace(AccessToken) Then
            Result.Unauthorized = True
            Return Result
        End If
        Dim BaseUrl As String = If(String.IsNullOrWhiteSpace(ApiBaseUrl), ApiBase, ApiBaseUrl).TrimEnd("/"c)
        Dim Response As HttpTextResponse = HttpGetWithBearer(BaseUrl & "/tunnel", AccessToken.Trim())
        If Response.NetworkError Then
            Result.NetworkError = True
            Result.ErrorMessage = "暂时无法连接 ChmlFrp 读取隧道列表，请检查网络后重试。"
            Return Result
        End If
        If Response.StatusCode = 401 OrElse Response.StatusCode = 403 Then
            Result.Unauthorized = True
            Return Result
        End If
        Try
            Dim Root As JObject = JObject.Parse(Response.Body)
            Dim Code As Integer = 0
            Integer.TryParse(JsonString(Root, "code"), Code)
            If Code = 401 OrElse Code = 403 Then
                Result.Unauthorized = True
                Return Result
            End If
            If Code <> 200 Then
                Result.ErrorMessage = "ChmlFrp 暂时无法返回隧道列表（" & Code & "）。"
                Return Result
            End If
            Dim DataToken As JToken = Root("data")
            If DataToken Is Nothing OrElse DataToken.Type = JTokenType.Null Then
                Result.Ok = True
                Return Result
            End If
            Dim Data As JArray = TryCast(DataToken, JArray)
            If Data Is Nothing Then
                Result.ErrorMessage = "ChmlFrp 返回的隧道列表格式无法识别。"
                Return Result
            End If
            For Each Item As JToken In Data
                Dim Obj As JObject = TryCast(Item, JObject)
                If Obj Is Nothing Then Continue For
                Dim Tunnel As New TunnelInfo With {
                    .Id = JsonInt(Obj, "id"),
                    .Name = JsonString(Obj, "name").Trim(),
                    .Type = JsonString(Obj, "type").Trim().ToLowerInvariant(),
                    .LocalIp = JsonString(Obj, "localip").Trim(),
                    .LocalPort = JsonInt(Obj, "nport"),
                    .RemotePort = JsonInt(Obj, "dorp"),
                    .NodeName = JsonString(Obj, "node").Trim(),
                    .NodeIp = JsonString(Obj, "node_ip").Trim(),
                    .ServerPort = JsonInt(Obj, "server_port"),
                    .NodeToken = JsonString(Obj, "node_token").Trim(),
                    .NodeState = JsonString(Obj, "nodestate").Trim(),
                    .State = JsonString(Obj, "state").Trim()
                }
                If Tunnel.NodeIp.Length = 0 Then Tunnel.NodeIp = JsonString(Obj, "ip").Trim()
                If Tunnel.LocalIp.Length = 0 Then Tunnel.LocalIp = "127.0.0.1"
                Result.Tunnels.Add(Tunnel)
            Next
            Result.Ok = True
            Result.ErrorMessage = ""
        Catch ex As Exception
            Result.ErrorMessage = "ChmlFrp 返回的隧道列表无法解析。"
        End Try
        Return Result
    End Function

    ''' <summary>
    ''' 按官方 /tunnel 返回顺序，自动选择第一条「结构可用且 state 为开启」的 TCP 隧道；有多条开启隧道时取列表中的第一条。
    ''' </summary>
    Public Shared Function ChooseBestTunnel(Tunnels As IEnumerable(Of TunnelInfo)) As TunnelInfo
        If Tunnels Is Nothing Then Return Nothing
        Return Tunnels.FirstOrDefault(Function(T) T IsNot Nothing AndAlso T.IsUsable AndAlso T.IsEnabled)
    End Function

    ''' <summary>
    ''' 恢复已保存的登录：访问令牌有效时直接取资料；过期或被拒绝时用刷新令牌换新令牌再取资料。
    ''' 网络失败时保留原会话，由界面决定是否显示上次缓存的用户名。
    ''' </summary>
    Public Shared Function SyncSession(Current As OAuthSession, Optional Issuer As String = Nothing, Optional ApiBaseUrl As String = Nothing) As SessionSyncResult
        Dim Outcome As New SessionSyncResult With {.Session = Current}
        If Current Is Nothing Then
            Outcome.Unauthorized = True
            Outcome.ErrorMessage = "没有可用的 ChmlFrp 登录信息。"
            Return Outcome
        End If
        Dim Now As Long = NowUnixMs()
        Dim AccessToken As String = If(Current.AccessToken, "").Trim()
        Dim Profile As ProfileResult = Nothing
        If AccessToken.Length > 0 AndAlso Current.ExpiresAtUnixMs > Now + 60000L Then
            Profile = FetchProfile(AccessToken, ApiBaseUrl)
            If Profile.Ok Then
                Outcome.Ok = True
                Outcome.Session = CreateUpdatedSession(Current, Profile, AccessToken, Current.RefreshToken, Current.ExpiresAtUnixMs)
                Return Outcome
            End If
            If Profile.NetworkError Then
                Outcome.NetworkError = True
                Outcome.ErrorMessage = Profile.ErrorMessage
                Return Outcome
            End If
        End If
        Dim RefreshToken As String = If(Current.RefreshToken, "").Trim()
        If RefreshToken.Length = 0 Then
            Outcome.Unauthorized = True
            Outcome.ErrorMessage = "ChmlFrp 登录已过期，请重新点击账号标签登录。"
            Return Outcome
        End If
        Dim Refreshed As TokenResult = RefreshAccessToken(RefreshToken, Issuer)
        If Not Refreshed.Ok Then
            If Refreshed.ErrorCode = "network_error" OrElse Refreshed.ErrorCode = "invalid_response" Then
                Outcome.NetworkError = True
                Outcome.ErrorMessage = "暂时无法连接 ChmlFrp 刷新登录状态，请稍后重试。"
            Else
                Outcome.Unauthorized = True
                Outcome.ErrorMessage = "ChmlFrp 登录已过期，请重新点击账号标签登录。"
            End If
            Return Outcome
        End If
        Dim LifetimeSeconds As Integer = If(Refreshed.ExpiresIn > 0, Refreshed.ExpiresIn, 300)
        Dim ExpiresAt As Long = Now + CLng(LifetimeSeconds) * 1000L
        Dim NextRefresh As String = If(String.IsNullOrWhiteSpace(Refreshed.RefreshToken), RefreshToken, Refreshed.RefreshToken.Trim())
        Profile = FetchProfile(Refreshed.AccessToken, ApiBaseUrl)
        If Not Profile.Ok Then
            If Profile.NetworkError Then
                Outcome.NetworkError = True
            Else
                Outcome.Unauthorized = Profile.Unauthorized
                If Not Outcome.Unauthorized Then Outcome.ErrorMessage = "获取 ChmlFrp 用户信息失败，请稍后重试。"
            End If
            Return Outcome
        End If
        Outcome.Ok = True
        Outcome.Session = CreateUpdatedSession(Current, Profile, Refreshed.AccessToken, NextRefresh, ExpiresAt)
        Return Outcome
    End Function

    Private Shared Function CreateUpdatedSession(Current As OAuthSession, Profile As ProfileResult, AccessToken As String, RefreshToken As String, ExpiresAtUnixMs As Long) As OAuthSession
        Dim Legacy As String = If(String.IsNullOrWhiteSpace(Profile.LegacyUserToken), Current.LegacyUserToken, Profile.LegacyUserToken.Trim())
        Return New OAuthSession With {
            .AccessToken = AccessToken,
            .RefreshToken = RefreshToken,
            .ExpiresAtUnixMs = ExpiresAtUnixMs,
            .Username = Profile.Username,
            .LegacyUserToken = Legacy,
            .AutoTunnelId = Current.AutoTunnelId,
            .AutoTunnelName = Current.AutoTunnelName
        }
    End Function

    Private Shared Function FriendlyOAuthError(Root As JObject, Fallback As String) As String
        Dim Description As String = JsonString(Root, "error_description").Trim()
        If Description.Length > 0 AndAlso Description.Length <= 120 Then Return Description
        Dim Code As String = JsonString(Root, "error").Trim()
        If Code.Length > 0 AndAlso Code.Length <= 60 Then Return Fallback & "（" & Code & "）"
        Return Fallback
    End Function

    Private Shared Function ParseTokenResponse(Response As HttpTextResponse) As TokenResult
        Dim Result As New TokenResult
        If Response.NetworkError Then
            Result.ErrorCode = "network_error"
            Result.ErrorMessage = "无法连接 ChmlFrp 账户服务，请检查网络后重试。"
            Return Result
        End If
        Try
            Dim Root As JObject = JObject.Parse(Response.Body)
            Dim Access As String = JsonString(Root, "access_token").Trim()
            If Access.Length > 0 Then
                Result.Ok = True
                Result.AccessToken = Access
                Result.RefreshToken = JsonString(Root, "refresh_token").Trim()
                Dim Expires As Integer
                If Not Integer.TryParse(JsonString(Root, "expires_in"), Expires) OrElse Expires <= 0 Then Expires = 300
                Result.ExpiresIn = Expires
                Dim TokenTypeText As String = JsonString(Root, "token_type").Trim()
                Result.TokenType = If(TokenTypeText.Length > 0, TokenTypeText, "Bearer")
                Return Result
            End If
            Result.ErrorCode = JsonString(Root, "error").Trim().ToLowerInvariant()
            Result.ErrorMessage = JsonString(Root, "error_description").Trim()
            If Result.ErrorCode.Length = 0 Then Result.ErrorCode = "invalid_response"
        Catch ex As Exception
            Result.ErrorCode = "invalid_response"
        End Try
        Return Result
    End Function

    Private Shared Function SanitizeUsername(Raw As String) As String
        If String.IsNullOrWhiteSpace(Raw) Then Return ""
        Dim Clean As New StringBuilder
        For Each C As Char In Raw.Trim()
            If Not Char.IsControl(C) Then Clean.Append(C)
            If Clean.Length >= 64 Then Exit For
        Next
        Return Clean.ToString().Trim()
    End Function

    Private Shared Function JsonString(Obj As JObject, Key As String) As String
        If Obj Is Nothing Then Return ""
        Dim Token As JToken = Obj(Key)
        If Token Is Nothing OrElse Token.Type = JTokenType.Null Then Return ""
        Return Token.ToString()
    End Function

    Private Shared Function JsonInt(Obj As JObject, Key As String) As Integer
        Dim Token As JToken = If(Obj Is Nothing, Nothing, Obj(Key))
        If Token Is Nothing OrElse Token.Type = JTokenType.Null Then Return 0
        If Token.Type = JTokenType.Integer Then Return Token.Value(Of Integer)()
        Dim Parsed As Integer
        If Integer.TryParse(Token.ToString().Trim(), Parsed) Then Return Parsed
        Dim Number As Double
        If Double.TryParse(Token.ToString().Trim(), Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, Number) Then Return CInt(Number)
        Return 0
    End Function

    Private Shared Function ReadText(Response As HttpWebResponse) As String
        If Response Is Nothing OrElse Response.GetResponseStream() Is Nothing Then Return ""
        Using Reader As New StreamReader(Response.GetResponseStream(), Encoding.UTF8)
            Return Reader.ReadToEnd()
        End Using
    End Function

    Private Shared Function HttpPostForm(Url As String, Fields As Dictionary(Of String, String)) As HttpTextResponse
        Dim Result As New HttpTextResponse
        Try
            Dim Request As HttpWebRequest = DirectCast(WebRequest.Create(Url), HttpWebRequest)
            Request.Method = "POST"
            Request.ContentType = "application/x-www-form-urlencoded; charset=utf-8"
            Request.Accept = "application/json"
            Request.UserAgent = "PCL-FrpLink/1.0"
            Request.Timeout = RequestTimeoutMs
            Request.ReadWriteTimeout = RequestTimeoutMs
            Request.AllowAutoRedirect = False
            Request.KeepAlive = False
            Request.ServicePoint.Expect100Continue = False
            Dim Pairs As New List(Of String)
            For Each Pair As KeyValuePair(Of String, String) In Fields
                Pairs.Add(Uri.EscapeDataString(Pair.Key) & "=" & Uri.EscapeDataString(If(Pair.Value, "")))
            Next
            Dim Body As Byte() = Encoding.UTF8.GetBytes(String.Join("&", Pairs))
            Request.ContentLength = Body.Length
            Using BodyStream As System.IO.Stream = Request.GetRequestStream()
                BodyStream.Write(Body, 0, Body.Length)
            End Using
            Try
                Using Response As HttpWebResponse = DirectCast(Request.GetResponse(), HttpWebResponse)
                    Result.StatusCode = CInt(Response.StatusCode)
                    Result.Body = ReadText(Response)
                End Using
            Catch ex As WebException
                Dim ErrorResponse As HttpWebResponse = TryCast(ex.Response, HttpWebResponse)
                If ErrorResponse Is Nothing Then
                    Result.NetworkError = True
                Else
                    Try
                        Result.StatusCode = CInt(ErrorResponse.StatusCode)
                        Result.Body = ReadText(ErrorResponse)
                    Catch readError As Exception
                        Result.NetworkError = True
                    Finally
                        ErrorResponse.Dispose()
                    End Try
                End If
            End Try
        Catch ex As Exception
            Result.NetworkError = True
        End Try
        Return Result
    End Function

    Private Shared Function HttpGetWithBearer(Url As String, AccessToken As String) As HttpTextResponse
        Dim Result As New HttpTextResponse
        Try
            Dim Request As HttpWebRequest = DirectCast(WebRequest.Create(Url), HttpWebRequest)
            Request.Method = "GET"
            Request.Accept = "application/json"
            Request.UserAgent = "PCL-FrpLink/1.0"
            Request.Timeout = RequestTimeoutMs
            Request.ReadWriteTimeout = RequestTimeoutMs
            Request.AllowAutoRedirect = False
            Request.KeepAlive = False
            Request.ServicePoint.Expect100Continue = False
            Request.Headers("Authorization") = "Bearer " & AccessToken
            Try
                Using Response As HttpWebResponse = DirectCast(Request.GetResponse(), HttpWebResponse)
                    Result.StatusCode = CInt(Response.StatusCode)
                    Result.Body = ReadText(Response)
                End Using
            Catch ex As WebException
                Dim ErrorResponse As HttpWebResponse = TryCast(ex.Response, HttpWebResponse)
                If ErrorResponse Is Nothing Then
                    Result.NetworkError = True
                Else
                    Try
                        Result.StatusCode = CInt(ErrorResponse.StatusCode)
                        Result.Body = ReadText(ErrorResponse)
                    Catch readError As Exception
                        Result.NetworkError = True
                    Finally
                        ErrorResponse.Dispose()
                    End Try
                End If
            End Try
        Catch ex As Exception
            Result.NetworkError = True
        End Try
        Return Result
    End Function

    '===============================
    '  本机会话保存：DPAPI（当前 Windows 用户）加密，不进入注册表明文、日志或邀请码
    '===============================

    Public Shared ReadOnly Property SessionFilePath As String
        Get
            Return System.IO.Path.Combine(LinkConfig.ConfigFolder, "ChmlFrp.session")
        End Get
    End Property

    Public Shared Function LoadSavedSession() As OAuthSession
        Try
            Dim FilePath As String = SessionFilePath
            If Not System.IO.File.Exists(FilePath) Then Return Nothing
            Dim ProtectedBytes As Byte() = System.IO.File.ReadAllBytes(FilePath)
            Dim PlainBytes As Byte() = ProtectedData.Unprotect(ProtectedBytes, Nothing, DataProtectionScope.CurrentUser)
            Dim Json As String = Encoding.UTF8.GetString(PlainBytes)
            Dim Saved As OAuthSession = JsonConvert.DeserializeObject(Of OAuthSession)(Json)
            If Saved Is Nothing OrElse (String.IsNullOrWhiteSpace(Saved.AccessToken) AndAlso String.IsNullOrWhiteSpace(Saved.RefreshToken)) Then Return Nothing
            Saved.Username = SanitizeUsername(Saved.Username)
            Return Saved
        Catch ex As Exception
            Return Nothing
        End Try
    End Function

    Public Shared Sub SaveSession(Session As OAuthSession)
        If Session Is Nothing Then
            ClearSession()
            Return
        End If
        Dim TempPath As String = SessionFilePath & ".tmp"
        Try
            System.IO.Directory.CreateDirectory(LinkConfig.ConfigFolder)
            Dim PlainBytes As Byte() = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(Session))
            Dim ProtectedBytes As Byte() = ProtectedData.Protect(PlainBytes, Nothing, DataProtectionScope.CurrentUser)
            System.IO.File.WriteAllBytes(TempPath, ProtectedBytes)
            If System.IO.File.Exists(SessionFilePath) Then
                System.IO.File.Replace(TempPath, SessionFilePath, Nothing)
            Else
                System.IO.File.Move(TempPath, SessionFilePath)
            End If
        Catch ex As Exception
            Try
                If System.IO.File.Exists(TempPath) Then System.IO.File.Delete(TempPath)
            Catch cleanupError As Exception
            End Try
            Throw
        End Try
    End Sub

    Public Shared Sub ClearSession()
        Try
            If System.IO.File.Exists(SessionFilePath) Then System.IO.File.Delete(SessionFilePath)
        Catch ex As Exception
        End Try
        Try
            Dim TempPath As String = SessionFilePath & ".tmp"
            If System.IO.File.Exists(TempPath) Then System.IO.File.Delete(TempPath)
        Catch ex As Exception
        End Try
    End Sub

End Class
