Imports System.Net
Imports System.Security.Cryptography
Imports System.Numerics

Public Class KugouHttpResponse
    Public Property StatusCode As Integer
    Public Property Bytes As Byte()
    Public Property SsaCode As String = ""
    Public Property SetCookies As New List(Of String)

    Public Function Text() As String
        If Bytes Is Nothing Then Return ""
        Return Encoding.UTF8.GetString(Bytes)
    End Function

    Public Function Json() As JObject
        Dim Raw As String = Text().Trim()
        If Raw.StartsWith("(") Then Raw = Raw.Trim("("c, ")"c)
        Return JObject.Parse(Raw)
    End Function
End Class

''' <summary>酷狗公开网页/客户端请求所需的摘要、签名与 AES/RSA 原语，全部在本进程计算。</summary>
Public Module KugouCrypto
    Public Const WebSalt As String = "NVPh5oo715z5DIWAeQlhMDsWXXQV4hwt"
    Public Const AndroidSalt As String = "OIlwieks28dk2k092lksi2UIkp"
    Public Const StandardAppId As String = "1005"
    Public Const StandardClientVer As String = "20489"
    Public Const StandardPublicModulusHex As String = "C8006ED03842D2628209BD314984CA5ED6CFE06E30C95F9D4704D9C49791D7A935BA950ECB0BC8EBF5F5994F0BAC927A7EB151B3C1DE343303FA539C83136ECCFD7D7E511E2DBCE18EAA9F784C9B50D443E75865979E0A5E216E46C684066A8D6B998580BBAA22D73F5790286BB14742E83244E44DB6D707FFE162C5C7002D45"

    Public Function Md5Hex(Value As String, Optional Upper As Boolean = False) As String
        Using Hasher = MD5.Create()
            Dim Bytes As Byte() = Hasher.ComputeHash(Encoding.UTF8.GetBytes(Value))
            Dim Text As String = BitConverter.ToString(Bytes).Replace("-", "")
            Return If(Upper, Text.ToUpperInvariant(), Text.ToLowerInvariant())
        End Using
    End Function

    Public Function SortedQuery(Values As IDictionary(Of String, String), Optional Upper As Boolean = False) As String
        Dim Builder As New StringBuilder()
        For Each Key As String In Values.Keys.OrderBy(Function(K) K, StringComparer.Ordinal)
            If Builder.Length > 0 Then Builder.Append("&"c)
            Builder.Append(WebUtility.UrlEncode(Key)).Append("="c).Append(WebUtility.UrlEncode(Values(Key)))
        Next
        Return Builder.ToString()
    End Function

    ''' <summary>酷狗 Web 签名：MD5(盐 + 按键排序的 key=value 串 + 请求体 + 盐)。</summary>
    Public Function SignWeb(Values As IDictionary(Of String, String), Optional Body As String = "", Optional Upper As Boolean = True) As String
        Dim Builder As New StringBuilder(WebSalt)
        For Each Key As String In Values.Keys.OrderBy(Function(K) K, StringComparer.Ordinal)
            Builder.Append(Key).Append("="c).Append(Values(Key))
        Next
        Builder.Append(Body).Append(WebSalt)
        Return Md5Hex(Builder.ToString(), Upper)
    End Function

    ''' <summary>标准版 Android 网关签名；保留小写十六进制与调用方提供的 JSON 文本顺序。</summary>
    Public Function SignAndroid(Values As IDictionary(Of String, String), Body As String) As String
        Dim Builder As New StringBuilder(AndroidSalt)
        For Each Key As String In Values.Keys.OrderBy(Function(K) K, StringComparer.Ordinal)
            Builder.Append(Key).Append("="c).Append(Values(Key))
        Next
        Builder.Append(If(Body, "")).Append(AndroidSalt)
        Return Md5Hex(Builder.ToString(), False)
    End Function

    Public Function RandomUpperAlnum(Length As Integer) As String
        Const Alphabet As String = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ"
        Dim RandomBytes(Length - 1) As Byte
        Using Rng = RandomNumberGenerator.Create()
            Rng.GetBytes(RandomBytes)
        End Using
        Return New String(RandomBytes.Select(Function(B) Alphabet(B Mod Alphabet.Length)).ToArray())
    End Function

    Public Function AesCbcEncryptHex(PlainText As String, Key As String, Iv As String) As String
        Using Cipher = System.Security.Cryptography.Aes.Create()
            Cipher.Mode = CipherMode.CBC
            Cipher.Padding = PaddingMode.PKCS7
            Cipher.KeySize = Encoding.UTF8.GetByteCount(Key) * 8
            Cipher.Key = Encoding.UTF8.GetBytes(Key)
            Cipher.IV = Encoding.UTF8.GetBytes(Iv)
            Using Encryptor = Cipher.CreateEncryptor()
                Dim Plain As Byte() = Encoding.UTF8.GetBytes(PlainText)
                Return BitConverter.ToString(Encryptor.TransformFinalBlock(Plain, 0, Plain.Length)).Replace("-", "").ToLowerInvariant()
            End Using
        End Using
    End Function

    ''' <summary>设备指纹协议使用 AES-128-CBC/PKCS7，结果按 Base64 传输。</summary>
    Public Function AesCbcEncryptBase64(PlainText As String, Key As String, Iv As String) As String
        Using Cipher = System.Security.Cryptography.Aes.Create()
            Cipher.Mode = CipherMode.CBC
            Cipher.Padding = PaddingMode.PKCS7
            Cipher.Key = Encoding.UTF8.GetBytes(Key)
            Cipher.IV = Encoding.UTF8.GetBytes(Iv)
            Using Encryptor = Cipher.CreateEncryptor()
                Dim Plain As Byte() = Encoding.UTF8.GetBytes(PlainText)
                Return Convert.ToBase64String(Encryptor.TransformFinalBlock(Plain, 0, Plain.Length))
            End Using
        End Using
    End Function

    Public Function AesCbcDecryptHex(CipherHex As String, Key As String, Iv As String) As String
        Dim CipherBytes As Byte() = HexToBytes(CipherHex)
        Using Algorithm = System.Security.Cryptography.Aes.Create()
            Algorithm.Mode = CipherMode.CBC
            Algorithm.Padding = PaddingMode.PKCS7
            Algorithm.Key = Encoding.UTF8.GetBytes(Key)
            Algorithm.IV = Encoding.UTF8.GetBytes(Iv)
            Using Decryptor = Algorithm.CreateDecryptor()
                Dim Plain As Byte() = Decryptor.TransformFinalBlock(CipherBytes, 0, CipherBytes.Length)
                Return Encoding.UTF8.GetString(Plain)
            End Using
        End Using
    End Function

    Public Function AesCbcDecryptBase64(CipherBase64 As String, Key As String, Iv As String) As String
        Dim CipherBytes As Byte() = Convert.FromBase64String(CipherBase64)
        Using Algorithm = System.Security.Cryptography.Aes.Create()
            Algorithm.Mode = CipherMode.CBC
            Algorithm.Padding = PaddingMode.PKCS7
            Algorithm.Key = Encoding.UTF8.GetBytes(Key)
            Algorithm.IV = Encoding.UTF8.GetBytes(Iv)
            Using Decryptor = Algorithm.CreateDecryptor()
                Dim Plain As Byte() = Decryptor.TransformFinalBlock(CipherBytes, 0, CipherBytes.Length)
                Return Encoding.UTF8.GetString(Plain)
            End Using
        End Using
    End Function

    ''' <summary>1024 位原始 RSA（右补零）；用于令牌交换和登录续期的 pk 字段。</summary>
    Public Function RsaRawHex(Plain As Byte(), ModulusHex As String) As String
        Dim Modulus As BigInteger = PositiveBigInteger(HexToBytes(ModulusHex))
        Dim Block(127) As Byte
        If Plain.Length > Block.Length Then Throw New CryptographicException("RSA block too large")
        Buffer.BlockCopy(Plain, 0, Block, 0, Plain.Length)
        Return RsaLowHex(Block, Modulus)
    End Function

    ''' <summary>RSAES-PKCS1-v1_5，1024 位公钥；用于设备注册的 p 参数。</summary>
    Public Function RsaPkcs1Hex(Plain As Byte(), ModulusHex As String) As String
        Dim Modulus As BigInteger = PositiveBigInteger(HexToBytes(ModulusHex))
        Dim Block(127) As Byte
        Dim PaddingLength As Integer = 128 - Plain.Length - 3
        If PaddingLength < 8 Then Throw New CryptographicException("RSA plaintext too large")
        Block(0) = 0
        Block(1) = 2
        Dim NonZero(0) As Byte
        Using Generator = RandomNumberGenerator.Create()
            For Index = 2 To PaddingLength + 1
                Do
                    Generator.GetBytes(NonZero)
                Loop While NonZero(0) = 0
                Block(Index) = NonZero(0)
            Next
        End Using
        Dim SeparatorOffset As Integer = PaddingLength + 2
        Block(SeparatorOffset) = 0
        Buffer.BlockCopy(Plain, 0, Block, SeparatorOffset + 1, Plain.Length)
        Return RsaLowHex(Block, Modulus)
    End Function

    Private Function RsaLowHex(Block As Byte(), Modulus As BigInteger) As String
        Dim Encoded As String = BigInteger.ModPow(PositiveBigInteger(Block), New BigInteger(65537), Modulus).ToString("x", Globalization.CultureInfo.InvariantCulture)
        ' .NET Framework BigInteger 的 x 格式会为正数补一个符号零；RSA 密文固定取低 1024 位。
        If Encoded.Length > 256 Then Encoded = Encoded.Substring(Encoded.Length - 256)
        Return Encoded.PadLeft(256, "0"c)
    End Function

    Public Function HexToBytes(Hex As String) As Byte()
        If String.IsNullOrEmpty(Hex) OrElse Hex.Length Mod 2 <> 0 Then Throw New FormatException("Invalid hexadecimal input")
        Dim Output(Hex.Length \ 2 - 1) As Byte
        For Index = 0 To Output.Length - 1
            Output(Index) = Convert.ToByte(Hex.Substring(Index * 2, 2), 16)
        Next
        Return Output
    End Function

    Private Function PositiveBigInteger(Bytes As Byte()) As BigInteger
        If Bytes.Length = 0 Then Return BigInteger.Zero
        ' .NET Framework 的 BigInteger(Byte()) 采用小端序；密码协议的模数/密文块均是大端序。
        Dim NeedsSignByte As Boolean = (Bytes(0) And 128) <> 0
        Dim LittleEndian(Bytes.Length + If(NeedsSignByte, 1, 0) - 1) As Byte
        For Index = 0 To Bytes.Length - 1
            LittleEndian(Index) = Bytes(Bytes.Length - 1 - Index)
        Next
        Return New BigInteger(LittleEndian)
    End Function
End Module

''' <summary>只允许 HTTPS、固定超时、有限响应体，并且异常文本不回显到日志。</summary>
Public Module KugouHttp
    Public Const DefaultTimeoutMs As Integer = 12000

    Public Function Send(Url As String, Optional Method As String = "GET", Optional Body As String = Nothing,
                         Optional Cookies As CookieContainer = Nothing, Optional Headers As IDictionary(Of String, String) = Nothing,
                         Optional ContentType As String = "application/x-www-form-urlencoded", Optional TimeoutMs As Integer = DefaultTimeoutMs,
                         Optional MaxBytes As Integer = 3 * 1024 * 1024, Optional CancellationToken As Threading.CancellationToken = Nothing) As KugouHttpResponse
        Dim Address As New Uri(Url, UriKind.Absolute)
        If Address.Scheme <> Uri.UriSchemeHttps OrElse Not String.IsNullOrEmpty(Address.UserInfo) Then Throw New MusicRiskException(MusicAvailability.NetworkError)
        If CancellationToken.IsCancellationRequested Then Throw New OperationCanceledException(CancellationToken)
        Dim Request As HttpWebRequest = CType(WebRequest.Create(Address), HttpWebRequest)
        Request.Method = Method
        Request.AllowAutoRedirect = False
        Request.AutomaticDecompression = DecompressionMethods.None
        Request.Timeout = TimeoutMs
        Request.ReadWriteTimeout = TimeoutMs
        Request.ServicePoint.Expect100Continue = False
        Request.KeepAlive = False
        Request.UserAgent = "Mozilla/5.0"
        Request.Referer = "https://www.kugou.com/"
        Request.Accept = "application/json, text/plain, */*"
        Request.Headers("Accept-Encoding") = "identity"
        Request.CookieContainer = Cookies
        If Headers IsNot Nothing Then
            For Each Pair In Headers
                Select Case Pair.Key.ToLowerInvariant()
                    Case "user-agent" : Request.UserAgent = Pair.Value
                    Case "referer" : Request.Referer = Pair.Value
                    Case "accept" : Request.Accept = Pair.Value
                    Case "content-type", "content-length", "connection", "host" : Continue For
                    Case Else : Request.Headers(Pair.Key) = Pair.Value
                End Select
            Next
        End If
        Using Registration = CancellationToken.Register(
            Sub()
                Try
                    Request.Abort()
                Catch
                End Try
            End Sub)
            Try
                If Body IsNot Nothing Then
                    Request.ContentType = ContentType
                    Dim Payload As Byte() = Encoding.UTF8.GetBytes(Body)
                    Request.ContentLength = Payload.Length
                    Using Stream = Request.GetRequestStream()
                        Stream.Write(Payload, 0, Payload.Length)
                    End Using
                End If
                Using Response = CType(Request.GetResponse(), HttpWebResponse)
                    Return ReadResponse(Response, MaxBytes)
                End Using
            Catch ex As WebException
                If CancellationToken.IsCancellationRequested Then Throw New OperationCanceledException(CancellationToken)
                If TypeOf ex.Response Is HttpWebResponse Then
                    Using Response = CType(ex.Response, HttpWebResponse)
                        Try
                            Dim Result As KugouHttpResponse = ReadResponse(Response, MaxBytes)
                            Return Result
                        Catch
                        End Try
                    End Using
                End If
                Throw New MusicRiskException(MusicAvailability.NetworkError)
            Catch ex As MusicRiskException
                Throw
            Catch ex As IOException
                If CancellationToken.IsCancellationRequested Then Throw New OperationCanceledException(CancellationToken)
                Throw New MusicRiskException(MusicAvailability.NetworkError)
            End Try
        End Using
    End Function

    Private Function ReadResponse(Response As HttpWebResponse, MaxBytes As Integer) As KugouHttpResponse
        Dim Output As New MemoryStream()
        Using Stream = Response.GetResponseStream()
            If Stream IsNot Nothing Then
                Dim Buffer(8191) As Byte
                Do
                    Dim Count As Integer = Stream.Read(Buffer, 0, Buffer.Length)
                    If Count <= 0 Then Exit Do
                    If Output.Length + Count > MaxBytes Then Throw New MusicRiskException(MusicAvailability.NetworkError)
                    Output.Write(Buffer, 0, Count)
                Loop
            End If
        End Using
        Dim Result As New KugouHttpResponse With {
            .StatusCode = CInt(Response.StatusCode), .Bytes = Output.ToArray(),
            .SsaCode = If(Response.Headers("ssa-code"), "")
        }
        Try
            Dim Values As String() = Response.Headers.GetValues("Set-Cookie")
            If Values IsNot Nothing Then Result.SetCookies.AddRange(Values)
        Catch
        End Try
        Return Result
    End Function

    Public Function JsonFrom(Response As KugouHttpResponse, Operation As String) As JObject
        If Response Is Nothing OrElse Response.StatusCode < 200 OrElse Response.StatusCode >= 300 Then
            If Response IsNot Nothing AndAlso Response.StatusCode = 429 Then
                MusicLog.Warn(Operation, "rate-limited", Response.StatusCode)
                Throw New MusicRiskException(MusicAvailability.VerificationRequired, Response.StatusCode)
            End If
            Throw New MusicRiskException(MusicAvailability.NetworkError, If(Response Is Nothing, 0, Response.StatusCode))
        End If
        If Not String.IsNullOrEmpty(Response.SsaCode) Then
            MusicLog.Warn(Operation, "ssa-verification", 0)
            Throw New MusicRiskException(MusicAvailability.VerificationRequired, 0)
        End If
        Try
            Return Response.Json()
        Catch
            Throw New MusicRiskException(MusicAvailability.NetworkError)
        End Try
    End Function
End Module

Public Module KugouJson
    Public Function Text(Value As JToken, ParamArray Names() As String) As String
        If Value Is Nothing Then Return ""
        For Each Name As String In Names
            Dim PropertyValue As JToken = Value(Name)
            If PropertyValue IsNot Nothing AndAlso (PropertyValue.Type = JTokenType.String OrElse PropertyValue.Type = JTokenType.Integer) Then
                Dim Result As String = PropertyValue.ToString()
                If Not String.IsNullOrWhiteSpace(Result) Then Return Result.Trim()
            End If
        Next
        Return ""
    End Function

    Public Function LongValue(Value As JToken, ParamArray Names() As String) As Long
        If Value Is Nothing Then Return 0
        For Each Name As String In Names
            Dim PropertyValue As JToken = Value(Name)
            If PropertyValue IsNot Nothing Then
                Dim Parsed As Long
                If System.Int64.TryParse(PropertyValue.ToString(), Parsed) Then Return Parsed
            End If
        Next
        Return 0
    End Function

    Public Function Arr(Value As JToken, Name As String) As JArray
        If Value Is Nothing Then Return New JArray()
        Dim PropertyValue As JToken = Value(Name)
        If PropertyValue IsNot Nothing AndAlso TypeOf PropertyValue Is JArray Then Return CType(PropertyValue, JArray)
        Return New JArray()
    End Function

    Public Function Obj(Value As JToken, Name As String) As JObject
        If Value Is Nothing Then Return Nothing
        Dim PropertyValue As JToken = Value(Name)
        If PropertyValue IsNot Nothing AndAlso TypeOf PropertyValue Is JObject Then Return CType(PropertyValue, JObject)
        Return Nothing
    End Function

    Public Function ErrorCode(Root As JObject) As Long
        If Root Is Nothing Then Return 0
        Dim Code As Long = LongValue(Root, "error_code", "err_code", "errcode")
        If Code <> 0 Then Return Code
        Dim Data As JObject = Obj(Root, "data")
        If Data IsNot Nothing Then Return LongValue(Data, "error_code", "err_code", "errcode")
        Return 0
    End Function

    Public Function IsVerification(Code As Long, Optional Message As String = "") As Boolean
        If Code = 30020 OrElse Code = 20028 Then Return True
        If String.IsNullOrEmpty(Message) Then Return False
        Return Message.Contains("本次请求需要验证") OrElse Message.IndexOf("security check", StringComparison.OrdinalIgnoreCase) >= 0 OrElse Message.Contains("滑动验证")
    End Function

    Public Function IsExpired(Code As Long) As Boolean
        Return Code = 20017 OrElse Code = 20018
    End Function
End Module
