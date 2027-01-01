Imports System.IO
Imports System.Threading.Tasks

Public Class WorldMuseumView
    Public Event CloseRequested()
    Private Instance As McInstance
    Private ScanGeneration As Integer
    Private DetailGeneration As Integer
    Private Selected As MuseumWorld

    Public Sub ShowInstance(Current As McInstance)
        If Not WorldMuseum.IsEnabled Then Return
        Instance = Current
        Reload()
    End Sub

    Public Sub CloseView()
        ScanGeneration += 1
        DetailGeneration += 1
    End Sub

    Private Async Sub Reload() Handles BtnReload.Click
        ScanGeneration += 1
        Dim Generation = ScanGeneration
        Dim PreviousFolder = Selected?.Folder
        WorldList.ItemsSource = Nothing
        ShowEmpty("正在读取存档…")
        LabCount.Text = "存档"
        If Instance Is Nothing Then
            LabInstance.Text = "当前未选择 Minecraft 实例"
            ShowEmpty("请先在启动页选中一个 Minecraft 版本。")
            Return
        End If
        LabInstance.Text = Instance.Name
        Try
            Dim GamePath = Instance.PathIndie
            Dim Worlds = Await Task.Run(Function() WorldMuseum.Scan(GamePath))
            RunInUi(
            Sub()
                If Generation <> ScanGeneration Then Return
                LabCount.Text = Worlds.Count & " 个存档"
                If Worlds.Count = 0 Then
                    ShowEmpty("这个实例还没有单人存档。先在游戏里创建一个世界吧。")
                    Return
                End If
                WorldList.ItemsSource = Worlds
                WorldList.SelectedItem = If(Worlds.FirstOrDefault(Function(World) World.Folder = PreviousFolder), Worlds(0))
            End Sub)
        Catch ex As Exception
            RunInUi(Sub()
                        If Generation = ScanGeneration Then ShowEmpty("无法读取这个实例的存档目录。")
                    End Sub)
            Logger.Warn(ex, "读取世界博物馆存档失败")
        End Try
    End Sub

    Private Sub ShowEmpty(Message As String)
        LabEmpty.Text = Message
        EmptyState.Visibility = Visibility.Visible
        WorldDetail.Visibility = Visibility.Collapsed
    End Sub

    Private Sub WorldList_SelectionChanged() Handles WorldList.SelectionChanged
        Selected = TryCast(WorldList.SelectedItem, MuseumWorld)
        DetailGeneration += 1
        If Selected Is Nothing Then Return
        EmptyState.Visibility = Visibility.Collapsed
        WorldDetail.Visibility = Visibility.Visible
        LabWorldName.Text = Selected.Name
        LabWorldName.ToolTip = Selected.Name
        LabWorldMeta.Text = Selected.DateLabel & If(Selected.Version = "", "", "  ·  " & Selected.Version)
        Stamp.Source = WorldMuseum.MakeStamp(Selected.Name)
        CoverBrush.ImageSource = Nothing
        PhotoList.ItemsSource = Nothing
        BtnPlay.Text = If(SupportsMuseumQuickPlay(Instance), "继续游玩", "启动游戏")
        BtnPlay.ToolTip = If(SupportsMuseumQuickPlay(Instance), "启动当前版本并进入此单人世界", "这个版本启动后，请在「单人游戏」里选择此存档")
        BtnPin.Text = "用于联机明信片"
        LabStatus.Text = ""
        DetailScroll.ScrollToHome()
        LoadAlbum(Selected)
    End Sub

    Private Async Sub LoadAlbum(World As MuseumWorld)
        DetailGeneration += 1
        Dim Generation = DetailGeneration
        Try
            Dim Assets = Await Task.Run(Function() (Cover:=WorldMuseum.LoadCover(World, 880), Photos:=WorldMuseum.Album(World), Pinned:=WorldMuseum.IsPinned(World)))
            RunInUi(
            Sub()
                If Generation <> DetailGeneration Then Return
                CoverBrush.ImageSource = Assets.Cover
                PhotoList.ItemsSource = Assets.Photos
                LabAlbum.Text = If(Assets.Photos.Count = 0, "添加属于这个世界的截图。", Assets.Photos.Count & " 张照片")
                BtnPin.Text = If(Assets.Pinned, "取消明信片封面", "用于联机明信片")
            End Sub)
        Catch ex As Exception
            RunInUi(Sub()
                        If Generation = DetailGeneration Then LabStatus.Text = "无法读取这个世界的相册设置。"
                    End Sub)
            Logger.Warn(ex, "读取世界相册失败")
        End Try
    End Sub

    Private Sub BtnPlay_Click() Handles BtnPlay.Click
        If Selected Is Nothing OrElse Instance Is Nothing Then Return
        If McLaunchLoader.State = LoadState.Loading Then
            LabStatus.Text = "已有游戏正在启动。"
            Return
        End If
        If Not Directory.Exists(Selected.Folder) Then
            LabStatus.Text = "这个存档已移动或删除，请刷新列表。"
            Return
        End If
        If McLaunchStart(New McLaunchOptions With {.Instance = Instance, .MuseumWorldFolder = Path.GetFileName(Selected.Folder)}) Then
            RaiseEvent CloseRequested()
        End If
    End Sub

    Private Sub BtnPin_Click() Handles BtnPin.Click
        If Selected Is Nothing Then Return
        Try
            Dim IsPinned = WorldMuseum.IsPinned(Selected)
            WorldMuseum.Pin(If(IsPinned, Nothing, Selected))
            BtnPin.Text = If(IsPinned, "用于联机明信片", "取消明信片封面")
            LabStatus.Text = If(IsPinned, "联机明信片恢复默认样式。", "导出联机明信片时将使用这个世界的封面和印章。")
        Catch ex As Exception
            LabStatus.Text = "无法保存明信片封面设置。"
            Logger.Warn(ex, "保存世界明信片封面失败")
        End Try
    End Sub

    Private Async Sub BtnAddPhotos_Click() Handles BtnAddPhotos.Click
        Dim World = Selected
        If World Is Nothing Then Return
        Dim Screenshots = Path.Combine(Instance.PathIndie, "screenshots")
        Dim Picker As New Microsoft.Win32.OpenFileDialog With {
            .Title = "添加世界截图", .Multiselect = True,
            .Filter = "图片 (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg",
            .InitialDirectory = If(Directory.Exists(Screenshots), Screenshots, Instance.PathIndie)
        }
        If Picker.ShowDialog(Window.GetWindow(Me)) <> True Then Return
        Dim Files = Picker.FileNames.Take(24).ToArray()
        Try
            Dim Added = Await Task.Run(
                Function()
                    Dim Valid = Files.Where(Function(Photo) WorldMuseum.LoadImage(Photo, 96) IsNot Nothing).ToArray()
                    If Valid.Length > 0 Then WorldMuseum.AddPhotos(World, Valid)
                    Return Valid.Length
                End Function)
            RunInUi(
            Sub()
                If World IsNot Selected Then Return
                LabStatus.Text = If(Added = 0, "没有读到可用的图片。", "已将图片加入相册。")
                LoadAlbum(World)
            End Sub)
        Catch ex As Exception
            RunInUi(Sub()
                        If World Is Selected Then LabStatus.Text = "添加截图失败。"
                    End Sub)
            Logger.Warn(ex, "添加世界相册截图失败")
        End Try
    End Sub

    Private Sub PhotoList_SelectionChanged() Handles PhotoList.SelectionChanged
        BtnSetCover.IsEnabled = TypeOf PhotoList.SelectedItem Is MuseumPhoto
    End Sub

    Private Sub BtnSetCover_Click() Handles BtnSetCover.Click
        Dim Photo = TryCast(PhotoList.SelectedItem, MuseumPhoto)
        If Selected Is Nothing OrElse Photo Is Nothing Then Return
        Try
            WorldMuseum.SetCover(Selected, Photo)
            LabStatus.Text = "已更新世界封面。"
            LoadAlbum(Selected)
        Catch ex As Exception
            LabStatus.Text = "无法保存世界封面。"
            Logger.Warn(ex, "保存世界封面失败")
        End Try
    End Sub

    Private Sub BtnOpenWorld_Click() Handles BtnOpenWorld.Click
        If Selected IsNot Nothing Then OpenExplorer(Selected.Folder & "\")
    End Sub

    Private Sub BtnBack_Click() Handles BtnBack.Click
        RaiseEvent CloseRequested()
    End Sub
End Class
