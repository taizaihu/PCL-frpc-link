Imports System.Diagnostics
Imports System.Runtime.InteropServices

''' <summary>
''' 把 frpc 放进 Windows Job Object，并设 KILL_ON_JOB_CLOSE。
''' 这样即使 PCL 被任务管理器强杀、崩溃，子进程也会被系统一起收走，不会留下孤儿 frpc 占着隧道。
''' </summary>
Public Class ProcessJob
    Implements IDisposable

    Private Handle As IntPtr = IntPtr.Zero

    Private Const JobObjectExtendedLimitInformation As Integer = 9
    Private Const JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE As UInteger = &H2000

    <StructLayout(LayoutKind.Sequential)>
    Private Structure IO_COUNTERS
        Public ReadOperationCount As ULong
        Public WriteOperationCount As ULong
        Public OtherOperationCount As ULong
        Public ReadTransferCount As ULong
        Public WriteTransferCount As ULong
        Public OtherTransferCount As ULong
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure JOBOBJECT_BASIC_LIMIT_INFORMATION
        Public PerProcessUserTimeLimit As Long
        Public PerJobUserTimeLimit As Long
        Public LimitFlags As UInteger
        Public MinimumWorkingSetSize As UIntPtr
        Public MaximumWorkingSetSize As UIntPtr
        Public ActiveProcessLimit As UInteger
        Public Affinity As UIntPtr
        Public PriorityClass As UInteger
        Public SchedulingClass As UInteger
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        Public BasicLimitInformation As JOBOBJECT_BASIC_LIMIT_INFORMATION
        Public IoInfo As IO_COUNTERS
        Public ProcessMemoryLimit As UIntPtr
        Public JobMemoryLimit As UIntPtr
        Public PeakProcessMemoryUsed As UIntPtr
        Public PeakJobMemoryUsed As UIntPtr
    End Structure

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode)>
    Private Shared Function CreateJobObjectW(SecurityAttributes As IntPtr, Name As String) As IntPtr
    End Function
    <DllImport("kernel32.dll", SetLastError:=True)>
    Private Shared Function SetInformationJobObject(JobHandle As IntPtr, InfoClass As Integer, Info As IntPtr, Length As UInteger) As Boolean
    End Function
    <DllImport("kernel32.dll", SetLastError:=True)>
    Private Shared Function AssignProcessToJobObject(JobHandle As IntPtr, ProcessHandle As IntPtr) As Boolean
    End Function
    <DllImport("kernel32.dll", SetLastError:=True)>
    Private Shared Function CloseHandle(hObject As IntPtr) As Boolean
    End Function

    ''' <summary>创建作业并把进程挂进去。失败时返回 Nothing（不阻断联机）。</summary>
    Public Shared Function Attach(Process As Process, Optional Name As String = "frpc") As ProcessJob
        If Process Is Nothing Then Return Nothing
        Try
            Dim Job As New ProcessJob
            Job.Handle = CreateJobObjectW(IntPtr.Zero, Nothing)
            If Job.Handle = IntPtr.Zero Then Return Nothing
            Dim Info As New JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            Info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            Dim Size As Integer = Marshal.SizeOf(GetType(JOBOBJECT_EXTENDED_LIMIT_INFORMATION))
            Dim Buffer As IntPtr = Marshal.AllocHGlobal(Size)
            Try
                Marshal.StructureToPtr(Info, Buffer, False)
                If Not SetInformationJobObject(Job.Handle, JobObjectExtendedLimitInformation, Buffer, CUInt(Size)) Then
                    Job.Dispose()
                    Return Nothing
                End If
            Finally
                Marshal.FreeHGlobal(Buffer)
            End Try
            If Not AssignProcessToJobObject(Job.Handle, Process.Handle) Then
                Job.Dispose()
                Return Nothing
            End If
            Return Job
        Catch ex As Exception
            Logger.Warn(ex, $"为 {Name} 创建 Job Object 失败")
            Return Nothing
        End Try
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        If Handle <> IntPtr.Zero Then
            '关闭句柄即触发 KILL_ON_JOB_CLOSE；调用前应确保进程已退出或本就该被结束
            CloseHandle(Handle)
            Handle = IntPtr.Zero
        End If
    End Sub

End Class
