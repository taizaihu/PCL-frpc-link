Imports System.Collections.Generic

''' <summary>PCL 管理的本地 MCDR 服务端状态。进程存在和 Minecraft 已就绪是两个独立事实。</summary>
Public Enum LocalMcdrState
    Stopped = 0
    Starting = 1
    Running = 2
    Stopping = 3
End Enum

Public Class LocalMcdrInstance
    Public Property Name As String = ""
    Public Property RootPath As String = ""
    Public Property WorkingDirectory As String = ""
    Public Property ServerPort As Integer = 25565
    Public Property GamePropertiesPath As String = ""
    Public Property IsFabric As Boolean = False

    Public ReadOnly Property DisplayName As String
        Get
            Return Name & "  ·  " & ServerPort
        End Get
    End Property
End Class

Public Class LocalMcdrConfig
    Public Property Root As String = "D:\severs"
    Public Property SelectedInstance As String = ""
    Public Property LaunchCommand As String = ""
End Class

Public Class LocalMcdrSnapshot
    Public Property State As LocalMcdrState = LocalMcdrState.Stopped
    Public Property InstanceRoot As String = ""
    Public Property InstanceName As String = ""
    Public Property ProcessAlive As Boolean = False
    Public Property ManagedByPcl As Boolean = False
    Public Property Mspt As Double? = Nothing
    Public Property Tps As Double? = Nothing
    Public Property Players As Integer? = Nothing
    Public Property SampledAtLocal As DateTime? = Nothing
    Public Property PlayersObservedAtLocal As DateTime? = Nothing
    Public Property LastError As String = ""
    Public Property BridgeVersion As String = ""
    Public Property StopTimedOut As Boolean = False
End Class

Public Class LocalMcdrRoomSnapshot
    Public Property CanCreate As Boolean = False
    Public Property CanClose As Boolean = False
    Public Property IsLoading As Boolean = False
    Public Property InviteCode As String = ""
    Public Property PublicEndpoint As String = ""
    Public Property Headline As String = "尚未创建房间"
    Public Property Detail As String = ""
    Public Property OwnedByMcdr As Boolean = False
End Class

Public Class LocalMcdrChangedEventArgs
    Inherits EventArgs
End Class
