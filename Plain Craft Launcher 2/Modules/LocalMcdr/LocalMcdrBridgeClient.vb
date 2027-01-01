Imports System.IO
Imports System.Net
Imports System.Text
Imports Newtonsoft.Json.Linq

''' <summary>只访问 MCDR 插件声明的回环端口。短超时，不复用可能指向旧进程的连接。</summary>
Public Module LocalMcdrBridgeClient

    Private Const HeaderName As String = "X-PCL-Bridge"

    Public Function Request(Session As JObject, Method As String, Path As String, Optional TimeoutMs As Integer = 700) As JObject
        If Session Is Nothing Then Throw New InvalidOperationException("MCDR 状态桥接会话不存在")
        Dim Port As Integer = CInt(Session.Value(Of Integer)("port"))
        Dim Token As String = Session.Value(Of String)("token")
        If Port < 1 OrElse Port > 65535 OrElse String.IsNullOrEmpty(Token) Then Throw New InvalidOperationException("MCDR 状态桥接会话格式错误")
        Dim Req As HttpWebRequest = CType(WebRequest.Create("http://127.0.0.1:" & Port & Path), HttpWebRequest)
        Req.Method = Method
        Req.Proxy = Nothing
        Req.Timeout = TimeoutMs
        Req.ReadWriteTimeout = TimeoutMs
        Req.KeepAlive = False
        Req.Headers(HeaderName) = Token
        If Method = "POST" Then Req.ContentLength = 0
        Using Response As HttpWebResponse = CType(Req.GetResponse(), HttpWebResponse)
            Using Reader As New StreamReader(Response.GetResponseStream(), Encoding.UTF8)
                Dim Text As String = Reader.ReadToEnd()
                Return JObject.Parse(Text)
            End Using
        End Using
    End Function

End Module
