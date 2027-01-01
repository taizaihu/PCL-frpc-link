Imports System.IO
Imports System.Windows.Media.Imaging

''' <summary>
''' 百宝箱页面。工具实现位于 Modules\Tools，本页只负责交互和展示；
''' 原有的今日人品、内存优化、自定义下载和回声洞入口继续保留。
''' </summary>
Public Class PageOtherTest

    '==================================================================
    ' 回声洞语录
    '==================================================================

    ''' <summary>
    ''' 社区留言语录库，用于「回声洞」随机展示。
    ''' </summary>
    Private Shared ReadOnly EchoCaveQuotes As String() = {
        "比钻石更强！",
        "BUGJANG!",
        "猪灵劲曲！",
        "床里面藏着 TNT！",
        "这么多留言中你偏偏看见我的，爱你么么哒",
        "我铸剑，你冰球，我们都有光明的未来！",
        "Deadline 是第一生产力！",
        "核电，轻而易举啊！",
        "今天也努力当咸鱼了呢",
        "MC 是我们的青春啊！",
        "烧烤炉制作教程：机械动力+瓦尔基里+我的世界+低配电脑",
        "Also try 新闻主页！",
        "由于目标计算机积极拒绝，无法连接。",
        "菌变，极限模式，随机种子，直接开始！",
        "龙猫得了 MVP！",
        "我的世界，启动！",
        "Look familiar？见此消息者，视为自愿加入超级地球！",
        "龙猫你玩 MC 吗",
        "正于此地，愿你找到想要的书。",
        "Also try SCP-CN-660-J!",
        "正于此地，愿你找到想要的 Mod 和整合包！",
        "Also try SCP-CN-048-J!",
        "愿光之种在每个人的心中萌发！",
        "任天堂就是世界的主宰！",
        "To be continued.",
        "脑子放假去了！",
        "黄瓜鸡蛋粥，好吃又美味！",
        "刷到此条的，一切都会如愿，所想所念一定能成功！",
        "当你觉得我咕了，但是我没咕，这也是一种咕！",
        "没有钻石块的可以用下界合金块代替！",
        "心脏停跳文学社！",
        "Vamos!",
        "50382 警告！",
        "Priority Crash Launcher!",
        "自己都不相信自己，那怎么会成功？",
        "Minecraft saves the world!",
        "那就当做没有 Bug 好了！",
        "试试泰拉瑞亚！",
        "向骰子低头！",
        "隐藏主题解锁给点提示行不行啊 QAQ！",
        "破产了启动器！",
        "泡菜龙启动器！",
        "劈柴驴启动器！",
        "碰瓷狼启动器！",
        "等泰拉瑞亚 2、半条命 3、巫师 4、辐射 5、老滚 6 发售了我就能玩上了，我真幸运！",
        "Keep your DETERMINATION.",
        "我东方永不过气！",
        "想拉萌新朋友一起玩 MC 的话，选一些简单的整合包更好入手哦！",
        "陌生人，虽然不认识你，但祝你早安，午安，晚安，事事平安 :)",
        "希望这个游戏可以给你带来更多的快乐！",
        "Also try Celeste!",
        "Also try The Witness!",
        "结束了？结束了。真结束了吗？如结束。",
        "一定不要贪小便宜去非微软平台购买 MC 账号，百分之九十五是黑卡账户！",
        "要恰饭的嘛！",
        "人生没有标准答案，去做自己认为正确的事！",
        "帅得体面，猫得明白！",
        "王泪天下第一！",
        "FLAG IS WIN!",
        "凌波微步，快乐的舞步。",
        "这个叫 TAS 的人是不是开挂了？",
        "For Super Earth!",
        "爽啊！",
        "支持正版 MC，加油！",
        "失之东隅，收之桑榆。",
        "让我们拜请白日铸炉。",
        "我再发回声洞我就是狗。",
        "骗你的，我本来就是 qwq",
        "开学哩。",
        "别点了，手不累吗？",
        "很好的 MOD，使我存档损坏。",
        "叶底藏花一度，梦里踏雪几回。",
        "另类本身就是一种出类拔萃。",
        "麻辣鸡翅真好吃！",
        "你好，已深度思考，用时 0 秒。",
        "服务器繁忙，请稍后再试。",
        "For the Emperor!",
        "如果你看到了这句话，一定会认真地读下去，读到最后就会发现这句话没有任何意义，恭喜浪费了一分钟。",
        "Wake up. It's time to go to school.",
        "反复下载的是游戏，回不到的是童年。",
        "有的人毕业了，有的人还没开学。",
        "在 38 度的太阳底下放寒假。",
        "Made in Abyss!",
        "这就是被央视点名表扬的游戏吗？",
        "吃水不忘挖井人，不要忘记这超赞的 PCL 是龙猫在支撑。",
        "我的世界我做主！",
        "早上好，中午好，晚上好。",
        "希望能在一些地方留下自己的一点痕迹。",
        "如果你看到这个，说明我的存在是有意义的。",
        "MC，启动！",
        "各个国家有各个国家的国歌。",
        "挖矿免费玩！",
        "宁可没用，不能没有。",
        "龙猫是龙猫，龙猫是龙猫，但龙猫不是龙猫。",
        "拜托，反复点击回声洞来看自己的投稿也太逊了。",
        "埋骨何须桑梓地。",
        "这很科学，但不 MC。",
        "我上我也行，但我不上。",
        "世间所有的相遇，都是久别重逢。",
        "做个快乐的矿工吧。",
        "钻石恒久远，一颗永流传。",
        "你玩游戏，不是游戏玩你。",
        "别熬夜玩游戏，小心被苦力怕盯上。",
        "一格水，万般情。",
        "此面向敌。",
        "我们终将在钻石层相遇。",
        "如果你不知道玩什么，那就玩 MC 吧。",
        "服务器在线人数：1，那个人是你。",
        "这不是 Bug，这是特性。",
        "红石使我快乐。",
        "泰拉瑞亚也很好玩，真的。",
        "会当凌绝顶，一览众山小。",
        "记得备份存档。",
        "存档丢失的痛苦，只有经历过才懂。",
        "你永远可以相信 MC。",
        "路漫漫其修远兮，吾将上下而求索。",
        "种田使人快乐。",
        "没有什么是挖矿解决不了的，如果有，就挖两次。",
        "挖到最后，挖到了自己。",
        "保持热爱，奔赴山海。",
        "今天的月亮真圆，适合出门冒险。",
        "请不要在服务器里放置 TNT。",
        "愿你所求皆如愿，所行化坦途。",
        "慢慢来，比较快。",
        "这个启动器很好用，谢谢你，龙猫。",
        "感谢每一位为 MC 社区做出贡献的人。",
        "玩得开心最重要。",
        "世界很大，地图很小。",
        "你的存档，你的世界。",
        "重启试试？",
        "一切都还来得及。",
        "愿你被这个世界温柔以待。",
        "回头看看，你已经走了很远。",
        "别怕，苦力怕也会怕水。",
        "下矿记得带火把。",
        "钻石是给有准备的人的。",
        "一切都会好起来的。",
        "保持好奇心。",
        "有时候，慢一点反而更好。",
        "珍重，再会。"
    }

    ''' <summary>
    ''' 随机返回一条社区留言。
    ''' </summary>
    Public Shared Function GetRandomCave() As String
        Return EchoCaveQuotes(RandomInteger(0, EchoCaveQuotes.Length - 1))
    End Function

    ''' <summary>
    ''' 随机返回一条提示文本。
    ''' </summary>
    Public Shared Function GetRandomHint() As String
        Return EchoCaveQuotes(RandomInteger(0, EchoCaveQuotes.Length - 1))
    End Function

    ''' <summary>
    ''' 随机返回一条预设提示（与 GetRandomHint 一致，保留以兼容既有调用）。
    ''' </summary>
    Public Shared Function GetRandomPresetHint() As String
        Return EchoCaveQuotes(RandomInteger(0, EchoCaveQuotes.Length - 1))
    End Function

    '==================================================================
    ' 今日人品
    '==================================================================

    ''' <summary>
    ''' 弹出附加使用条款，同意后给出今日人品值。
    ''' 结果由「用户名 + 日期」哈希决定，同一天同一账号结果一致。
    ''' </summary>
    Public Shared Sub Jrrp(Optional ShowHint As Boolean = True)
        Dim TermsText As String =
            $"在查看结果前，请先同意以下附加使用条款：{vbCrLf}{vbCrLf}" &
            "1. 我知晓并了解 PCL 的今日人品功能完全没有出 Bug。" & vbCrLf &
            "2. PCL 不对使用本软件所间接造成的一切财产损失（如砸电脑等）负责。"
        If MyMsgBox(TermsText, "今日人品 - 附加使用条款", "同意并查看结果", "再见") <> 1 Then Return
        Dim Result As Integer = CalcJrrp()
        Dim Comment As String = JrrpComment(Result)
        Dim Message As String = $"你今天的人品值是：{Result} / 100{vbCrLf}{vbCrLf}{Comment}"
        If ShowHint Then Hint($"今日人品：{Result} / 100", HintType.Blue)
        MyMsgBox(Message, "今日人品", "好的")
    End Sub

    ''' <summary>
    ''' 计算今日人品值（0-100），同一天同一用户名结果稳定。
    ''' </summary>
    Private Shared Function CalcJrrp() As Integer
        Try
            '优先用当前登录名（正版/离线均可用），同一天同一账号结果稳定
            Dim UserName As String = McLoginName()
            If String.IsNullOrEmpty(UserName) Then UserName = Settings.Get(Of String)("LoginLegacyName")
            If String.IsNullOrEmpty(UserName) Then UserName = "PCL"
            Dim Seed As String = UserName & "|" & Date.Now.ToString("yyyy-MM-dd")
            Dim Hash As Integer = 17
            For Each C As Char In Seed
                Hash = Hash * 31 + AscW(C)
                Hash = Hash And &H7FFFFFFF
            Next
            Return Hash Mod 101
        Catch ex As Exception
            Logger.Warn(ex, "计算今日人品失败")
            Return RandomInteger(0, 100)
        End Try
    End Function

    ''' <summary>
    ''' 根据人品值给出评语。
    ''' </summary>
    Private Shared Function JrrpComment(Value As Integer) As String
        Select Case True
            Case Value >= 95 : Return "天选之子！今天下矿必出钻石。"
            Case Value >= 85 : Return "运气极佳，适合挑战新内容。"
            Case Value >= 70 : Return "诸事顺利，可以放心开新档。"
            Case Value >= 50 : Return "平稳的一天，稳扎稳打即可。"
            Case Value >= 30 : Return "运气一般，记得多带点火把。"
            Case Value >= 10 : Return "今天不太顺，建议先备份存档。"
            Case Else : Return "出门记得带盾牌，别碰 TNT。"
        End Select
    End Function

    '==================================================================
    ' 内存优化
    '==================================================================

    Private Shared _MemoryOptimizing As Boolean = False

    ''' <summary>
    ''' 执行内存优化，返回 (是否成功, 可用内存变化量字节, 提示文本)。
    ''' 说明：本实现完全在当前进程内完成，不再通过 UAC 提权另起进程，
    '''       避免弹出权限框后主界面卡在「正在优化中」。
    '''       无管理员权限时同样可以清理自己可见进程的工作集。
    ''' </summary>
    Public Shared Function MemoryOptimize(Optional ShowHint As Boolean = False) As (Success As Boolean, DeltaBytes As Long, Message As String)
        If _MemoryOptimizing Then
            Return (False, 0, "内存优化正在进行中，请稍候……")
        End If
        _MemoryOptimizing = True
        Try
            Dim Before As Long = GetAvailableMemory()
            '1. 清空各进程工作集
            Dim Handled As Integer = EmptyWorkingSetAll()
            '2. 自身垃圾回收
            Try
                GC.Collect()
                GC.WaitForPendingFinalizers()
                GC.Collect()
                GC.WaitForPendingFinalizers()
            Catch ex As Exception
                Logger.Warn(ex, "垃圾回收失败")
            End Try
            '3. 给系统一点时间回收
            Thread.Sleep(800)
            Dim After As Long = GetAvailableMemory()
            Dim Delta As Long = After - Before
            Dim Text As String
            If Delta > 1024 * 1024 Then
                Text = $"优化完成，可用内存增加了 {StringUtils.FormatByteSize(Delta)}。{vbCrLf}当前可用内存：{StringUtils.FormatByteSize(After)}（已处理 {Handled} 个进程）"
            Else
                Text = $"优化完成，已经优化到最佳状态。{vbCrLf}当前可用内存：{StringUtils.FormatByteSize(After)}（已处理 {Handled} 个进程）"
            End If
            If ShowHint Then Hint(Text.Replace(vbCrLf, " "), HintType.Green)
            Logger.Info($"内存优化完成：{StringUtils.FormatByteSize(Before)} → {StringUtils.FormatByteSize(After)}，处理 {Handled} 个进程")
            Return (True, Delta, Text)
        Catch ex As Exception
            Logger.Error(ex, "内存优化失败")
            If ShowHint Then Hint("内存优化失败：" & ex.Message, HintType.Red)
            Return (False, 0, "内存优化失败：" & ex.Message)
        Finally
            _MemoryOptimizing = False
        End Try
    End Function

    ''' <summary>
    ''' 兼容既有调用的无返回值版本。
    ''' </summary>
    Public Shared Sub MemoryOptimizeInternal(ShowHint As Boolean)
        MemoryOptimize(ShowHint)
    End Sub

    Private Shared Function GetAvailableMemory() As Long
        Try
            Return CLng(My.Computer.Info.AvailablePhysicalMemory)
        Catch
            Return 0
        End Try
    End Function

    '------------------------------------------------------------------
    ' 工作集清理（把各进程占用的物理内存还回系统）
    ' 原理：对每个可打开的进程调用 EmptyWorkingSet，使其工作集被裁剪，
    '       从而释放物理内存。需要管理员权限才能处理其他用户的进程。
    '------------------------------------------------------------------

    Private Declare Function OpenProcess Lib "kernel32" (dwDesiredAccess As Integer, bInheritHandle As Boolean, dwProcessId As Integer) As IntPtr
    Private Declare Function CloseHandle Lib "kernel32" (hObject As IntPtr) As Boolean
    Private Declare Function EmptyWorkingSet Lib "psapi" (hProcess As IntPtr) As Boolean

    Private Const PROCESS_QUERY_INFORMATION As Integer = &H400
    Private Const PROCESS_SET_QUOTA As Integer = &H100

    ''' <summary>
    ''' 清空所有可访问进程的工作集，返回成功处理的进程数量。
    ''' </summary>
    Private Shared Function EmptyWorkingSetAll() As Integer
        Dim Handled As Integer = 0
        Dim ProcessList As Process() = Nothing
        Try
            ProcessList = Process.GetProcesses()
        Catch ex As Exception
            Logger.Warn(ex, "获取进程列表失败")
            Return 0
        End Try
        For Each P As Process In ProcessList
            Dim Handle As IntPtr = IntPtr.Zero
            Try
                Handle = OpenProcess(PROCESS_QUERY_INFORMATION Or PROCESS_SET_QUOTA, False, P.Id)
                If Handle <> IntPtr.Zero Then
                    If EmptyWorkingSet(Handle) Then Handled += 1
                End If
            Catch
                '单个进程失败不影响其它进程
            Finally
                If Handle <> IntPtr.Zero Then CloseHandle(Handle)
                P.Dispose()
            End Try
        Next
        Logger.Info($"已清空 {Handled} 个进程的工作集")
        Return Handled
    End Function


    '==================================================================
    ' 清理垃圾
    '==================================================================

    Private Shared _CleanBusy As Boolean

    ''' <summary>外部事件入口：交给页面统一处理确认、联机保护和重启。</summary>
    Public Shared Sub RubbishClear()
        RunInUi(
        Sub()
            RunCleanWorkflowAsync(FrmOtherTest)
        End Sub)
    End Sub

    Private Shared Async Sub RunCleanWorkflowAsync(Page As PageOtherTest)
        If _CleanBusy Then
            Hint("垃圾清理正在进行中，请稍候……", HintType.Blue)
            Return
        End If
        _CleanBusy = True
        Try
            Page?.SetCleanBusyState(True, "正在检查游戏、下载任务和联机状态……")
            Dim Blocking As String = Await Task.Run(Function() ToolboxCleaner.GetBlockingReason())
            If Blocking IsNot Nothing Then
                Hint(Blocking, HintType.Red)
                Page?.SetCleanBusyState(False, Blocking)
                Return
            End If
            If McFolderList.Count = 0 Then
                Dim NoFolder As String = "还没有找到 Minecraft 游戏文件夹。请先在启动页选择一个游戏目录，再回来清理。"
                Hint(NoFolder, HintType.Red)
                Page?.SetCleanBusyState(False, NoFolder)
                Return
            End If
            Dim FolderSnapshot As String() = McFolderList.Select(Function(Item) Item.Location).Where(Function(Item) Not String.IsNullOrWhiteSpace(Item)).ToArray()
            Dim ConfirmText As String =
                "即将清理游戏目录和各版本目录中的日志、崩溃报告、旧原生库，以及 PCL 默认位置的缓存。" & vbCrLf & vbCrLf &
                "虽然这些通常是可删除的垃圾文件，仍请确认其中没有你要保留的内容。清理完成后 PCL 会自动重启。" & vbCrLf &
                "正在开房、等待进服或游戏正在运行时不会执行清理。"
            If MyMsgBox(ConfirmText, "清理确认", "继续清理", "取消", IsWarn:=True) <> 1 Then
                Page?.SetCleanBusyState(False, "已取消清理。")
                Return
            End If
            ' 确认期间可能有游戏启动或联机状态变化，删除前重新检查一次。
            Blocking = Await Task.Run(Function() ToolboxCleaner.GetBlockingReason())
            If Blocking IsNot Nothing Then
                Hint(Blocking, HintType.Red)
                Page?.SetCleanBusyState(False, Blocking)
                Return
            End If
            Page?.SetCleanBusyState(True, "正在清理游戏垃圾……")
            Dim CleanResult As ToolboxCleanResult = Await Task.Run(Function() ToolboxCleaner.Clear(FolderSnapshot, PathTemp))
            If CleanResult.DeletedCount = 0 Then
                Dim EmptyText As String = If(CleanResult.FailedCount > 0, "没有找到可以清理的文件，部分目录暂时无法访问。", "没有找到任何可以清理的文件！")
                Hint(EmptyText, HintType.Blue)
                Page?.SetCleanBusyState(False, EmptyText)
                Return
            End If
            Dim Summary As String = $"清理了 {CleanResult.DeletedCount} 个文件！"
            If CleanResult.FailedCount > 0 Then Summary &= vbCrLf & $"另有 {CleanResult.FailedCount} 项暂时无法清理，已跳过。"
            Logger.Info($"百宝箱清理完成：删除 {CleanResult.DeletedCount} 个文件，跳过 {CleanResult.FailedCount} 项")
            Dim RestartBlocking As String = Await Task.Run(Function() ToolboxCleaner.GetBlockingReason())
            If RestartBlocking IsNot Nothing Then
                Summary &= vbCrLf & "检测到新的游戏、下载或联机活动，本次不会自动重启。请稍后手动重新打开 PCL。"
                Hint(Summary.Replace(vbCrLf, " "), HintType.Blue)
                Page?.SetCleanBusyState(False, Summary)
                Return
            End If
            Summary &= vbCrLf & "PCL 即将自动重启……"
            Page?.SetCleanBusyState(False, Summary)
            MyMsgBox(Summary, "缓存已清理", "好的", IsWarn:=False)
            Try
                ' --wait 会让新实例等待当前实例释放单例互斥量，再走原有安全退出流程。
                StartProcess(PathExe, "--wait")
                FrmMain.EndProgram(False)
            Catch ex As Exception
                Logger.Warn(ex, "清理完成后启动新 PCL 进程失败")
                Hint("垃圾已清理，但自动重启失败。请手动关闭并重新打开 PCL。", HintType.Red)
            End Try
        Catch ex As Exception
            Logger.Warn(ex, "百宝箱清理流程失败")
            Hint("清理垃圾失败：" & ex.Message, HintType.Red)
            Page?.SetCleanBusyState(False, "清理垃圾失败：" & ex.Message)
        Finally
            _CleanBusy = False
            If Page IsNot Nothing Then Page.BtnRubbishClear.IsEnabled = True
        End Try
    End Sub

    Private Sub SetCleanBusyState(Busy As Boolean, Optional Message As String = Nothing)
        BtnRubbishClear.IsEnabled = Not Busy
        If Message IsNot Nothing Then LabRubbishResult.Text = Message
    End Sub

    '==================================================================
    ' 自定义下载
    '==================================================================

    Private Shared Function GetDefaultDownloadFolder() As String
        Dim DefaultFolder As String = Settings.Get(Of String)("CacheDownloadFolder")
        If String.IsNullOrWhiteSpace(DefaultFolder) Then DefaultFolder = Path.Combine(Paths.AppData, "PCL", "Downloads")
        Return DefaultFolder
    End Function

    ''' <summary>
    ''' 从网址推断保存文件名；只保留最后一段，避免路径穿越。
    ''' </summary>
    Private Shared Function InferFileName(Check As Uri) As String
        Dim Name As String = ""
        Try
            Name = Path.GetFileName(Uri.UnescapeDataString(Check.LocalPath))
        Catch
        End Try
        If String.IsNullOrWhiteSpace(Name) Then Name = "download_" & GetTimeMs() & ".bin"
        Return Name
    End Function

    ''' <summary>
    ''' 外部事件入口与界面共用：Url 为地址；FileName 可为文件名或完整保存路径；Folder 为可选的保存目录。
    ''' 两参调用且第二项为空 → 使用 PCL 下载文件夹 + 网址推断文件名；
    ''' 第二项是已存在目录或以斜杠结尾 → 视为目录；是带盘符/分隔符的路径 → 视为完整文件路径。
    ''' </summary>
    Public Shared Sub StartCustomDownload(Url As String, FileName As String, Optional Folder As String = Nothing)
        If String.IsNullOrWhiteSpace(Url) Then
            Hint("请填写下载网址。", HintType.Red)
            Return
        End If
        Dim Check As Uri = Nothing
        If Not Uri.TryCreate(Url.Trim(), UriKind.Absolute, Check) OrElse
           (Check.Scheme <> "http" AndAlso Check.Scheme <> "https") Then
            Hint("下载网址格式不正确，需要以 http 或 https 开头。", HintType.Red)
            Return
        End If
        Dim UrlFileName As String = InferFileName(Check)
        Dim Supplied As String = If(FileName, "").Trim().Trim(""""c, " "c)
        Dim FolderArg As String = If(Folder, "").Trim().Trim(""""c, " "c)
        Dim Target As String
        Try
            If FolderArg <> "" Then
                Dim Leaf As String = If(Supplied = "", "", Path.GetFileName(Supplied))
                If Leaf = "" OrElse Leaf = "未知" Then Leaf = UrlFileName
                Target = Path.Combine(FolderArg, Leaf)
            ElseIf Supplied = "" Then
                Target = Path.Combine(GetDefaultDownloadFolder(), UrlFileName)
            ElseIf Directory.Exists(Supplied) OrElse Supplied.EndsWith("\") OrElse Supplied.EndsWith("/") Then
                Target = Path.Combine(Supplied, UrlFileName)
            ElseIf Path.IsPathRooted(Supplied) OrElse Supplied.Contains("\") OrElse Supplied.Contains("/") Then
                Target = Supplied
            Else
                Target = Path.Combine(GetDefaultDownloadFolder(), Path.GetFileName(Supplied))
            End If
            Target = Path.GetFullPath(Target)
        Catch ex As Exception
            Hint("保存路径无效：" & ex.Message, HintType.Red)
            Return
        End Try

        Dim TargetDir As String = ""
        Try
            TargetDir = Path.GetDirectoryName(Target)
        Catch
        End Try
        If String.IsNullOrWhiteSpace(TargetDir) Then
            Hint("保存路径无效，请检查后重试。", HintType.Red)
            Return
        End If
        Try
            Directory.CreateDirectory(TargetDir)
        Catch ex As Exception
            Hint("无法创建目标文件夹：" & ex.Message, HintType.Red)
            Return
        End Try

        Dim DisplayName As String = Path.GetFileName(Target)
        Dim PartPath As String = Path.Combine(TargetDir, ".pcl-download-" & Guid.NewGuid().ToString("N") & ".tmp")
        RunInThread(Sub()
            Dim InStream As IO.Stream = Nothing
            Dim OutStream As IO.FileStream = Nothing
            Dim Response As Net.HttpWebResponse = Nothing
            Try
                Hint($"开始下载 {DisplayName} ……", HintType.Blue)
                Logger.Info($"自定义下载：{Url} → {Target}")
                Dim Request As Net.HttpWebRequest = CType(Net.WebRequest.Create(Url.Trim()), Net.HttpWebRequest)
                Request.Timeout = 60000
                Request.ReadWriteTimeout = 60000
                Request.UserAgent = $"PCL2/{VersionBaseName}"
                Request.AllowAutoRedirect = True
                Response = CType(Request.GetResponse(), Net.HttpWebResponse)
                Dim TotalLen As Long = Response.ContentLength
                InStream = Response.GetResponseStream()
                OutStream = New IO.FileStream(PartPath, IO.FileMode.CreateNew, IO.FileAccess.Write, IO.FileShare.None)
                Dim Buffer(81919) As Byte
                Dim Received As Long = 0
                Dim LastReport As Long = 0
                Do
                    Dim ReadCount As Integer = InStream.Read(Buffer, 0, Buffer.Length)
                    If ReadCount <= 0 Then Exit Do
                    OutStream.Write(Buffer, 0, ReadCount)
                    Received += ReadCount
                    '每 500KB 汇报一次进度
                    If Received - LastReport > 512000 Then
                        LastReport = Received
                        Dim Percent As String = If(TotalLen > 0, $"，已下载 {Received * 100 \ TotalLen}%", "")
                        Hint($"正在下载 {DisplayName}{Percent} ……", HintType.Blue)
                    End If
                Loop
                OutStream.Flush()
                OutStream.Close() : OutStream = Nothing
                InStream.Close() : InStream = Nothing
                Response.Close() : Response = Nothing
                If TotalLen >= 0 AndAlso Received <> TotalLen Then Throw New IOException($"下载不完整：期望 {TotalLen} 字节，实际只收到 {Received} 字节")
                CommitCustomDownload(PartPath, Target)
                Logger.Info($"自定义下载完成：{Target}（{StringUtils.FormatByteSize(New FileInfo(Target).Length)}）")
                Hint($"下载完成：{DisplayName}", HintType.Green)
                RunInUi(Sub() OpenExplorer(TargetDir & "\"))
            Catch ex As Exception
                Logger.Error(ex, $"自定义下载失败：{Url}")
                Hint("下载失败：" & ex.Message, HintType.Red)
                Try
                    If OutStream IsNot Nothing Then OutStream.Dispose()
                    If InStream IsNot Nothing Then InStream.Dispose()
                    If Response IsNot Nothing Then Response.Close()
                    If File.Exists(PartPath) Then File.Delete(PartPath)
                Catch
                End Try
            End Try
        End Sub)
    End Sub

    Private Shared Sub CommitCustomDownload(PartPath As String, Target As String)
        If File.Exists(Target) Then
            File.Replace(PartPath, Target, Nothing)
        Else
            File.Move(PartPath, Target)
        End If
    End Sub

    '==================================================================
    ' 页面事件
    '==================================================================

    Private Sub PageOtherTest_Loaded(sender As Object, e As RoutedEventArgs) Handles Me.Loaded
        PanBack.ScrollToHome()
        '初始化一句随机留言
        LabRandomHint.Text = GetRandomCave()
        _DefaultServerIcon = LoadPackBitmap("pack://application:,,,/Plain Craft Launcher 2;component/Images/Tools/DefaultServer.png")
        ImgServerIcon.Source = _DefaultServerIcon
        If ComboAvatarSize.Items.Count = 0 Then
            ComboAvatarSize.Items.Add(New MyComboBoxItem With {.Content = "64×64"})
            ComboAvatarSize.Items.Add(New MyComboBoxItem With {.Content = "96×96"})
            ComboAvatarSize.Items.Add(New MyComboBoxItem With {.Content = "128×128"})
            ComboAvatarSize.SelectedIndex = 0
        End If
    End Sub

    Private Sub PageOtherTest_Unloaded(sender As Object, e As RoutedEventArgs) Handles Me.Unloaded
        ToolboxMotdRenderer.StopAnimation(LabServerMotd)
    End Sub

    Private Sub BtnJrrp_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnJrrp.Click
        Jrrp(ShowHint:=True)
        Try
            LabJrrpResult.Text = $"你的人品值是 {CalcJrrp()} / 100。{vbCrLf}{JrrpComment(CalcJrrp())}"
        Catch ex As Exception
            Logger.Warn(ex, "刷新今日人品显示失败")
        End Try
    End Sub

    Private Sub BtnMemoryOptimize_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnMemoryOptimize.Click
        LabMemoryResult.Text = "正在优化中，请稍候……"
        BtnMemoryOptimize.IsEnabled = False
        RunInThread(Sub()
            Dim Result = MemoryOptimize(ShowHint:=True)
            RunInUi(Sub()
                LabMemoryResult.Text = Result.Message
                BtnMemoryOptimize.IsEnabled = True
            End Sub)
        End Sub)
    End Sub

    Private Sub BtnRubbishClear_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRubbishClear.Click
        RunCleanWorkflowAsync(Me)
    End Sub

    Private Sub BtnCustomDownload_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnCustomDownload.Click
        StartCustomDownload(TextCustomUrl.Text, TextCustomPath.Text)
    End Sub

    ''' <summary>
    ''' 选择保存位置。
    ''' </summary>
    Private Sub BtnBrowsePath_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnBrowsePath.Click
        Try
            Dim Dialog As New Microsoft.Win32.SaveFileDialog() With {
                .Title = "选择保存位置",
                .Filter = "所有文件|*.*",
                .FileName = GetFileNameFromUrl(TextCustomUrl.Text)
            }
            If Dialog.ShowDialog(FrmMain) = True Then TextCustomPath.Text = Dialog.FileName
        Catch ex As Exception
            Logger.Warn(ex, "打开保存对话框失败")
            Hint("打开保存对话框失败：" & ex.Message, HintType.Red)
        End Try
    End Sub

    ''' <summary>
    ''' 从网址推断文件名，失败时返回默认值。
    ''' </summary>
    Private Shared Function GetFileNameFromUrl(Url As String) As String
        Try
            Dim U As New Uri(Url.Trim())
            Dim Name As String = Path.GetFileName(U.LocalPath)
            If Not String.IsNullOrWhiteSpace(Name) Then Return Name
        Catch
        End Try
        Return "download.bin"
    End Function

    Private Sub BtnRandomHint_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnRandomHint.Click
        LabRandomHint.Text = GetRandomCave()
    End Sub

    '==================================================================
    ' 瞅眼服务器
    '==================================================================

    Private _ServerQueryVersion As Integer
    Private _DefaultServerIcon As BitmapImage

    Private Shared Function LoadPackBitmap(UriText As String) As BitmapImage
        Dim Item As New BitmapImage()
        Item.BeginInit()
        Item.UriSource = New Uri(UriText, UriKind.Absolute)
        Item.CacheOption = BitmapCacheOption.OnLoad
        Item.EndInit()
        Item.Freeze()
        Return Item
    End Function

    Private Shared Function LoadBitmapBytes(Bytes As Byte()) As BitmapImage
        If Bytes Is Nothing OrElse Bytes.Length = 0 Then Return Nothing
        Try
            Using Stream As New MemoryStream(Bytes, False)
                Dim Item As New BitmapImage()
                Item.BeginInit()
                Item.CacheOption = BitmapCacheOption.OnLoad
                Item.StreamSource = Stream
                Item.EndInit()
                Item.Freeze()
                Return Item
            End Using
        Catch
            Return Nothing
        End Try
    End Function

    Private Async Sub BtnServerQuery_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnServerQuery.Click
        Dim Address As String = If(TextServerAddress.Text, "").Trim()
        If Address.Length = 0 Then
            Hint("请输入服务器地址。", HintType.Red)
            Return
        End If
        _ServerQueryVersion += 1
        Dim Version As Integer = _ServerQueryVersion
        BtnServerQuery.IsEnabled = False
        BorderServerResult.Visibility = Visibility.Visible
        ToolboxMotdRenderer.StopAnimation(LabServerMotd)
        LabServerMotd.Text = ""
        LabServerTitle.Foreground = Brushes.White
        LabServerTitle.Text = "查询中..."
        ImgServerIcon.Source = _DefaultServerIcon
        LabServerPlayer.Text = "-/-"
        LabServerLatency.Text = ""
        LabServerLatency.ClearValue(TextBlock.ForegroundProperty)
        ToolTipService.SetToolTip(LabServerPlayer, Nothing)
        Try
            Dim Result As ToolboxServerResult = Await ToolboxServerQuery.QueryAsync(Address)
            If Version <> _ServerQueryVersion Then Return
            ImgServerIcon.Source = If(LoadBitmapBytes(Result.Favicon), _DefaultServerIcon)
            LabServerTitle.Foreground = Brushes.White
            LabServerTitle.Text = "Minecraft 服务器"
            ToolboxMotdRenderer.Render(LabServerMotd, Result.Motd)
            LabServerPlayer.Text = $"{Result.OnlinePlayers}/{Result.MaxPlayers}"
            If Result.PlayerNames.Count > 0 Then
                ToolTipService.SetToolTip(LabServerPlayer, String.Join(vbCrLf, Result.PlayerNames))
            Else
                ToolTipService.SetToolTip(LabServerPlayer, Nothing)
            End If
            LabServerLatency.Text = $"{Result.LatencyMs}ms"
            Dim LatencyColor As Color
            If Result.LatencyMs < 150 Then
                LatencyColor = Color.FromRgb(&H55, &HCC, &H55)
            ElseIf Result.LatencyMs < 400 Then
                LatencyColor = Color.FromRgb(&HFF, &HAA, &H0)
            Else
                LatencyColor = Color.FromRgb(&HFF, &H55, &H55)
            End If
            Dim LatencyBrush As New SolidColorBrush(LatencyColor)
            LatencyBrush.Freeze()
            LabServerLatency.Foreground = LatencyBrush
        Catch ex As ToolboxServerQueryException
            If Version <> _ServerQueryVersion Then Return
            ShowServerQueryError(ex.Message)
            Hint(ex.Message, HintType.Red)
        Catch ex As Exception
            If Version <> _ServerQueryVersion Then Return
            Logger.Warn(ex, "查询服务器状态失败")
            ShowServerQueryError("服务器查询失败，请稍后重试。")
            Hint("服务器查询失败，请稍后重试。", HintType.Red)
        Finally
            If Version = _ServerQueryVersion Then BtnServerQuery.IsEnabled = True
        End Try
    End Sub

    Private Sub ShowServerQueryError(Message As String)
        ToolboxMotdRenderer.StopAnimation(LabServerMotd)
        LabServerMotd.Text = ""
        LabServerTitle.Foreground = Brushes.Red
        LabServerTitle.Text = Message
        ImgServerIcon.Source = _DefaultServerIcon
        LabServerPlayer.Text = "-/-"
        LabServerLatency.Text = ""
        LabServerLatency.ClearValue(TextBlock.ForegroundProperty)
        ToolTipService.SetToolTip(LabServerPlayer, Nothing)
    End Sub

    '==================================================================
    ' 皮肤头像生成器
    '==================================================================

    Private _AvatarSkin As BitmapSource
    Private _AvatarHead As BitmapSource

    Private Sub BtnAvatarSelect_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnAvatarSelect.Click
        Dim Dialog As New Microsoft.Win32.OpenFileDialog() With {
            .Title = "选择皮肤文件",
            .Filter = "PNG 皮肤图片 (*.png)|*.png"
        }
        If Dialog.ShowDialog(FrmMain) <> True Then Return
        Try
            _AvatarSkin = ToolboxAvatar.LoadSkin(Dialog.FileName)
            _AvatarHead = Nothing
            RegenerateAvatarPreview()
            LabAvatarState.Text = $"已载入皮肤：{Path.GetFileName(Dialog.FileName)}"
            Hint("头像生成成功！", HintType.Green)
        Catch ex As Exception
            _AvatarSkin = Nothing
            _AvatarHead = Nothing
            ImgAvatar.Source = Nothing
            BorderAvatarPreview.Visibility = Visibility.Collapsed
            LabAvatarState.Text = ex.Message
            Hint(ex.Message, HintType.Red)
        End Try
    End Sub

    Private Sub ComboAvatarSize_SelectionChanged(sender As Object, e As SelectionChangedEventArgs) Handles ComboAvatarSize.SelectionChanged
        If _AvatarSkin IsNot Nothing Then RegenerateAvatarPreview()
    End Sub

    Private Function SelectedAvatarSize() As Integer
        Select Case ComboAvatarSize.SelectedIndex
            Case 1 : Return 96
            Case 2 : Return 128
            Case Else : Return 64
        End Select
    End Function

    Private Sub RegenerateAvatarPreview()
        If _AvatarSkin Is Nothing Then Return
        Try
            _AvatarHead = ToolboxAvatar.CreateHead(_AvatarSkin, SelectedAvatarSize())
            ImgAvatar.Source = _AvatarHead
            BorderAvatarPreview.Visibility = Visibility.Visible
            Dim SizeText As String = SelectedAvatarSize().ToString()
            LabAvatarState.Text = "已生成 " & SizeText & "×" & SizeText & " 头像，可点击保存头像导出 PNG。"
        Catch ex As Exception
            _AvatarHead = Nothing
            ImgAvatar.Source = Nothing
            BorderAvatarPreview.Visibility = Visibility.Collapsed
            LabAvatarState.Text = "生成头像失败：" & ex.Message
            Hint(LabAvatarState.Text, HintType.Red)
        End Try
    End Sub

    Private Sub BtnAvatarSave_Click(sender As Object, e As MouseButtonEventArgs) Handles BtnAvatarSave.Click
        If _AvatarHead Is Nothing Then
            Hint("请先选择皮肤！", HintType.Red)
            Return
        End If
        Dim Dialog As New Microsoft.Win32.SaveFileDialog() With {
            .Title = "保存头像",
            .Filter = "PNG 图片 (*.png)|*.png",
            .FileName = "Head.png",
            .AddExtension = True,
            .DefaultExt = ".png"
        }
        If Dialog.ShowDialog(FrmMain) <> True Then Return
        Try
            ToolboxAvatar.SavePng(_AvatarHead, Dialog.FileName)
            LabAvatarState.Text = "头像保存成功！"
            Hint("头像保存成功！", HintType.Green)
        Catch ex As Exception
            Logger.Warn(ex, "保存皮肤头像失败")
            LabAvatarState.Text = "保存头像失败：" & ex.Message
            Hint(LabAvatarState.Text, HintType.Red)
        End Try
    End Sub

End Class
