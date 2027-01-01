''' <summary>
''' 联机通道后端统一接口。
''' 房主侧负责建立一条到公网的反向隧道，对外暴露 host:port；加入方不需要实现。
''' </summary>
Public Interface ILinkRunner

    ''' <summary>
    ''' 启动隧道。不阻塞；结果通过 OnReady / OnFail 回调。
    ''' </summary>
    Sub Start()

    ''' <summary>
    ''' 停止隧道并清理进程。可重复调用。
    ''' </summary>
    Sub [Stop]()

    ''' <summary>
    ''' 当前公网地址（"host:port"）。未就绪返回 Nothing。
    ''' </summary>
    Function GetEndpoint() As String

    ''' <summary>
    ''' 就绪回调，参数为公网地址。
    ''' </summary>
    Property OnReady As Action(Of String)

    ''' <summary>
    ''' 失败回调。
    ''' </summary>
    Property OnFail As Action(Of Exception)

End Interface
