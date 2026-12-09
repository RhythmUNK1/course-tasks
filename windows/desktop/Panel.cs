using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace CourseTaskPanel
{
    public sealed class CourseTask
    {
        public string platform { get; set; }
        public string platformLabel { get; set; }
        public string id { get; set; }
        public string course { get; set; }
        public string title { get; set; }
        public string category { get; set; }
        public string url { get; set; }
        public string linkType { get; set; }
        public long? deadline { get; set; }
        public bool overdueFlag { get; set; }
    }

    public sealed class PlatformStatus
    {
        public string label { get; set; }
        public bool ok { get; set; }
        public string message { get; set; }
    }

    public sealed class Cache
    {
        public string collectedAt { get; set; }
        public CourseTask[] tasks { get; set; }
        public PlatformStatus[] platforms { get; set; }
    }

    public sealed class Appearance
    {
        public bool liquidGlass { get; set; }
        public bool desktopWidget { get; set; }
        public bool? followWallpaperEngine { get; set; }
    }

    public sealed class Heading
    {
        public string Label { get; set; }
        public int Count { get; set; }
    }

    public sealed class TaskRow
    {
        internal static readonly string[] Groups = { "已逾期", "今天", "明天", "本周", "之后", "无截止时间" };
        public CourseTask Task { get; private set; }
        public bool Done { get; private set; }
        public bool Overdue { get { return !Done && Group == 0; } }
        public string DueLabel { get; private set; }
        public string Details { get; private set; }
        public string LinkLabel { get; private set; }
        public string LinkHint { get; private set; }
        public string AccessibleTitle { get { return Task.title + "，" + LinkHint; } }
        public string DoneHint { get { return Done ? "恢复待办" : "标为已完成"; } }
        internal int Group { get; private set; }

        internal TaskRow(CourseTask task, bool done, DateTime now)
        {
            Task = task;
            Done = done;
            DateTime? deadline = null;
            if (task.deadline > 0 && task.deadline <= 253402300799999L)
                deadline = DateTimeOffset.FromUnixTimeMilliseconds(task.deadline.Value).LocalDateTime;
            var monday = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
            if (task.overdueFlag || deadline < now) Group = 0;
            else if (!deadline.HasValue) Group = 5;
            else if (deadline.Value.Date == now.Date) Group = 1;
            else if (deadline.Value.Date == now.Date.AddDays(1)) Group = 2;
            else if (deadline < monday.AddDays(7)) Group = 3;
            else Group = 4;

            DueLabel = deadline.HasValue ? deadline.Value.ToString(Group == 1 || Group == 2 ? "HH:mm" : "M/d HH:mm") : "";
            Details = String.Join(" · ", new[] { task.platformLabel, task.course, task.category }
                .Where(part => !String.IsNullOrWhiteSpace(part)).Distinct());
            LinkLabel = task.linkType == "course" ? "作业列表 ↗" :
                task.linkType == "platform" ? "平台 ↗" : "打开 ↗";
            LinkHint = task.linkType == "course" ? "在 Edge 打开课程作业列表" :
                task.linkType == "platform" ? "在 Edge 打开对应平台" : "在 Edge 打开任务";
        }
    }

    internal sealed class Panel
    {
        internal readonly Window Window;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        private readonly DispatcherTimer searchDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        private readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        private readonly DispatcherTimer wallpaperClock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        private readonly WallpaperEngine wallpaperEngine = new WallpaperEngine();
        private readonly Forms.NotifyIcon tray;
        private readonly Forms.ToolStripMenuItem widgetMenu;
        private readonly SyncNotice notice;
        private readonly TextBox search;
        private readonly ListBox list;
        private readonly Button login;
        private readonly Button refresh;
        private readonly Button category;
        private readonly TextBlock status;
        private readonly ToggleButton[] platformFilters;
        private readonly ToggleButton doneFilter;
        private Cache cache;
        private HashSet<string> done;
        private Theme theme;
        private DesktopWidget widget;
        private bool liquidGlass;
        private bool widgetEnabled;
        private bool followWallpaperEngine;
        private bool readingTheme;
        private int themeRequest;
        private Color? wallpaperEngineColor;
        private bool syncing;
        private string syncDetail;
        private SyncProgress syncProgress;
        private int operationNumber;
        private string platform;
        private string taskCategory;
        private bool busy;
        private bool opening;
        private bool exiting;
        private bool placed;

        internal Panel(bool enableTray = true)
        {
            using (var stream = typeof(Panel).Assembly.GetManifestResourceStream("CourseTaskPanel.Panel.xaml"))
                Window = (Window)XamlReader.Load(stream);

            search = Control<TextBox>("SearchBox");
            list = Control<ListBox>("TaskList");
            login = Control<Button>("LoginButton");
            refresh = Control<Button>("RefreshButton");
            category = Control<Button>("CategoryFilter");
            status = Control<TextBlock>("StatusText");
            notice = new SyncNotice(Window);
            platformFilters = new[] { Control<ToggleButton>("AllFilter"), Control<ToggleButton>("KetangpaiFilter"),
                Control<ToggleButton>("ChaoxingFilter") };
            doneFilter = Control<ToggleButton>("DoneFilter");
            cache = Read<Cache>("tasks.json") ?? new Cache();
            done = new HashSet<string>(Read<string[]>("done.json") ?? new string[0], StringComparer.Ordinal);
            var appearance = Read<Appearance>("appearance.json");
            liquidGlass = appearance == null || appearance.liquidGlass;
            widgetEnabled = appearance != null && appearance.desktopWidget;
            followWallpaperEngine = appearance == null || appearance.followWallpaperEngine != false;
            theme = Theme.Read();
            Window.SourceInitialized += delegate { ApplyAppearance(); };
            Window.PreviewMouseMove += MoveGlassHighlight;

            Control<Grid>("TitleBar").MouseLeftButtonDown += delegate
            {
                try { Window.DragMove(); } catch (InvalidOperationException) { }
            };
            Control<Button>("HideButton").Click += delegate { Window.Hide(); };
            Control<Button>("SettingsButton").Click += delegate { ShowSettings(); };
            category.Click += delegate { ShowCategories(); };
            refresh.Click += async delegate { await Refresh(); };
            login.Click += delegate { ShowLoginOptions(); };
            search.TextChanged += delegate
            {
                Control<TextBlock>("SearchHint").Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                searchDelay.Stop();
                searchDelay.Start();
            };
            searchDelay.Tick += delegate { searchDelay.Stop(); RenderList(); };
            BindPlatform(platformFilters[0], null);
            BindPlatform(platformFilters[1], "ketangpai");
            BindPlatform(platformFilters[2], "chaoxing");
            doneFilter.Click += delegate { RenderList(); };
            list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(RowClick));
            Window.PreviewKeyDown += PanelKeyDown;
            Window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (exiting || !enableTray) return;
                e.Cancel = true;
                Window.Hide();
            };
            clock.Tick += delegate
            {
                if (Window.IsVisible && !search.IsKeyboardFocused) RenderList();
                else UpdateWidgetRows();
            };
            if (enableTray)
            {
                tray = new Forms.NotifyIcon { Text = "课程任务面板", Icon = System.Drawing.Icon.ExtractAssociatedIcon(LocalFiles.Executable) };
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("打开课程任务", null, delegate { Show(); });
                menu.Items.Add("刷新任务", null, async delegate { await Refresh(); });
                widgetMenu = new Forms.ToolStripMenuItem("桌面小组件") { Checked = widgetEnabled };
                widgetMenu.Click += delegate { ToggleWidget(!widgetEnabled); };
                menu.Items.Add(widgetMenu);
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("退出面板", null, delegate { Exit(); });
                tray.ContextMenuStrip = menu;
                tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e)
                { if (e.Button == Forms.MouseButtons.Left) Show(); };
                tray.Visible = true;
                clock.Start();
                wallpaperClock.Tick += async delegate { await UpdateTheme(false); };
                SetWallpaperPolling();
                SystemEvents.UserPreferenceChanged += PreferencesChanged;
            }
            ApplyAppearance();
            RenderList();
            SetStatus(CacheStatus());
            if (enableTray && widgetEnabled) ShowWidget();
        }

        private T Control<T>(string name) where T : class { return (T)Window.FindName(name); }

        private T Read<T>(string name) where T : class
        {
            var file = Path.Combine(LocalFiles.Data, name);
            try { return File.Exists(file) ? json.Deserialize<T>(File.ReadAllText(file)) : null; }
            catch (IOException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        private bool HasSession { get { return File.Exists(Path.Combine(LocalFiles.Data, "session.dpapi")); } }

        private IEnumerable<CourseTask> Tasks
        {
            get { return (cache.tasks ?? new CourseTask[0]).Where(task => task != null && !String.IsNullOrWhiteSpace(task.id)); }
        }

        private void BindPlatform(ToggleButton button, string value)
        {
            button.Click += delegate
            {
                platform = value;
                foreach (var other in platformFilters) other.IsChecked = other == button;
                RenderList();
            };
        }

        private void RenderList()
        {
            var now = DateTime.Now;
            var query = search.Text.Trim();
            var showDone = doneFilter.IsChecked == true;
            var rows = Tasks.Where(task => (platform == null || task.platform == platform) &&
                (taskCategory == null || task.category == taskCategory) && done.Contains(task.id) == showDone &&
                (query.Length == 0 || new[] { task.title, task.course, task.category }.Any(value =>
                    (value ?? "").IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)))
                .Select(task => new TaskRow(task, showDone, now)).ToList();
            var blocks = new List<object>();
            foreach (var group in rows.GroupBy(row => row.Group).OrderBy(group => group.Key))
            {
                blocks.Add(new Heading { Label = TaskRow.Groups[group.Key], Count = group.Count() });
                blocks.AddRange(group.OrderBy(row => row.Task.deadline ?? Int64.MaxValue).ThenBy(row => row.Task.title));
            }
            list.ItemsSource = blocks;
            Control<TextBlock>("CountText").Text = rows.Count + (showDone ? " 项已完成" : " 项待办");
            Control<StackPanel>("Empty").Visibility = rows.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
            Control<TextBlock>("EmptyTitle").Text = showDone ? "没有已完成任务" : !HasSession && !Tasks.Any()
                ? "连接课程平台" : query.Length > 0 || platform != null || taskCategory != null ? "没有匹配的任务" : "这里暂时没有待办";
            Control<TextBlock>("EmptyDetail").Text = showDone ? "在任务左侧打勾后，可在这里查看。" :
                !HasSession && !Tasks.Any() ? "点「Edge 登录」，登录课堂派或学习通后即可同步。" :
                query.Length > 0 || platform != null || taskCategory != null ? "换个关键词，或调整筛选条件。" : "";
            UpdateWidgetRows();
        }

        private void UpdateWidgetRows()
        {
            if (widget == null) return;
            var now = DateTime.Now;
            var rows = Tasks.Where(task => !done.Contains(task.id))
                .Select(task => new TaskRow(task, false, now))
                .OrderBy(row => row.Group).ThenBy(row => row.Task.deadline ?? Int64.MaxValue)
                .ThenBy(row => row.Task.title).ToArray();
            widget.UpdateTasks(rows, HasSession || Tasks.Any());
        }

        private void UpdateWidgetActivity()
        {
            if (widget != null) widget.SetActivity(syncing ? syncDetail : status.Text, busy, syncing, syncProgress);
        }

        private void ShowWidget()
        {
            if (widget == null)
            {
                widget = new DesktopWidget(Refresh, OpenTask, Show, () => ToggleWidget(false));
                widget.Window.SourceInitialized += delegate { widget.ApplyTheme(theme, liquidGlass); };
                widget.ApplyTheme(theme, liquidGlass);
            }
            UpdateWidgetRows();
            widget.Show();
            UpdateWidgetActivity();
        }

        private void ToggleWidget(bool visible)
        {
            try
            {
                SaveAppearance(liquidGlass, visible);
                widgetEnabled = visible;
                if (widgetMenu != null) widgetMenu.Checked = visible;
                if (visible) ShowWidget();
                else if (widget != null) widget.Window.Hide();
            }
            catch (Exception error) { SetStatus("无法更新桌面小组件 · " + error.Message); }
        }

        private async void RowClick(object sender, RoutedEventArgs e)
        {
            var control = e.OriginalSource as ButtonBase;
            var row = control == null ? null : control.DataContext as TaskRow;
            if (row == null) return;
            if (control is CheckBox)
            {
                var updated = new HashSet<string>(done, StringComparer.Ordinal);
                if (row.Done) updated.Remove(row.Task.id);
                else updated.Add(row.Task.id);
                try
                {
                    LocalFiles.Write(Path.Combine(LocalFiles.Data, "done.json"), json.Serialize(updated));
                    done = updated;
                }
                catch (Exception error) { SetStatus("无法保存完成状态 · " + error.Message); }
                RenderList();
                return;
            }
            await OpenTask(row.Task);
        }

        private async Task OpenTask(CourseTask task)
        {
            if (opening) return;
            try
            {
                opening = true;
                var result = await Worker.Run("open", null, task.url ?? "");
                if (result.ExitCode != 0 || !busy) SetStatus(result.Status);
            }
            catch (Exception error) { SetStatus("无法打开 Edge · " + error.Message); }
            finally { opening = false; }
        }

        private void ShowCategories()
        {
            var menu = new ContextMenu { PlacementTarget = category };
            AddCategory(menu, null);
            foreach (var name in Tasks.Select(task => task.category).Where(name => !String.IsNullOrWhiteSpace(name))
                .Distinct().OrderBy(name => name))
                AddCategory(menu, name);
            menu.IsOpen = true;
        }

        private void AddCategory(ContextMenu menu, string name)
        {
            var item = new MenuItem { Header = name ?? "所有类型", IsCheckable = true, IsChecked = name == taskCategory };
            item.Click += delegate
            {
                taskCategory = name;
                category.Content = name == null ? "类型 ▾" : name + " ▾";
                RenderList();
            };
            menu.Items.Add(item);
        }

        private void ShowSettings()
        {
            var menu = new ContextMenu { PlacementTarget = Control<Button>("SettingsButton") };
            var startup = new MenuItem { Header = "登录 Windows 后启动", IsCheckable = true, IsChecked = Startup.Enabled };
            startup.Click += delegate
            {
                try
                {
                    Startup.Set(startup.IsChecked);
                    SetStatus(startup.IsChecked ? "已开启开机启动" : "已关闭开机启动");
                }
                catch (Exception error) { SetStatus("无法更新开机启动 · " + error.Message); }
            };
            var exit = new MenuItem { Header = "退出面板" };
            exit.Click += delegate { Exit(); };
            var appearance = new MenuItem { Header = "外观" };
            AddAppearanceOption(appearance, "液态玻璃", true);
            AddAppearanceOption(appearance, "莫奈实色", false);
            var desktopWidget = new MenuItem { Header = "桌面小组件", IsCheckable = true, IsChecked = widgetEnabled };
            desktopWidget.Click += delegate { ToggleWidget(desktopWidget.IsChecked); };
            var wallpaperOption = new MenuItem
            {
                Header = "跟随 Wallpaper Engine 取色",
                IsCheckable = true,
                IsChecked = followWallpaperEngine,
            };
            wallpaperOption.Click += async delegate
            {
                try
                {
                    PersistAppearance(liquidGlass, widgetEnabled, wallpaperOption.IsChecked);
                    followWallpaperEngine = wallpaperOption.IsChecked;
                    SetWallpaperPolling();
                    await UpdateTheme(true);
                }
                catch (Exception error) { SetStatus("无法保存取色设置 · " + error.Message); }
            };
            foreach (var item in new object[] { startup, appearance, wallpaperOption, desktopWidget, new Separator(), exit })
                menu.Items.Add(item);
            menu.IsOpen = true;
        }

        private void AddAppearanceOption(MenuItem menu, string label, bool useGlass)
        {
            var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = liquidGlass == useGlass };
            item.Click += delegate
            {
                try
                {
                    SaveAppearance(useGlass, widgetEnabled);
                    liquidGlass = useGlass;
                    ApplyAppearance();
                }
                catch (Exception error) { SetStatus("无法保存外观 · " + error.Message); }
            };
            menu.Items.Add(item);
        }

        private void SaveAppearance(bool glass, bool showWidget)
        {
            PersistAppearance(glass, showWidget, followWallpaperEngine);
        }

        private void PersistAppearance(bool glass, bool showWidget, bool followWallpaper)
        {
            LocalFiles.Write(Path.Combine(LocalFiles.Data, "appearance.json"),
                json.Serialize(new Appearance { liquidGlass = glass, desktopWidget = showWidget,
                    followWallpaperEngine = followWallpaper }));
        }

        private void ApplyAppearance()
        {
            bool acrylic = GlassBackdrop.Apply(Window, liquidGlass && theme.CanBlend, theme.Dark);
            theme.Apply(Window.Resources, liquidGlass && !SystemParameters.HighContrast, acrylic);
            if (widget != null) widget.ApplyTheme(theme, liquidGlass);
        }

        private void MoveGlassHighlight(object sender, MouseEventArgs e)
        {
            if (!liquidGlass || !theme.CanBlend || !SystemParameters.ClientAreaAnimation) return;
            var target = Control<Border>("GlassHighlight");
            var highlight = target.Background as RadialGradientBrush;
            if (highlight == null || highlight.IsFrozen || target.ActualWidth <= 0) return;
            var pointer = e.GetPosition(target);
            if (pointer.Y > target.ActualHeight) return;
            double x = Math.Max(0.06, Math.Min(0.94, pointer.X / target.ActualWidth));
            var center = new Point(x, 0.10);
            if (Math.Abs(center.X - highlight.Center.X) < 0.018) return;
            highlight.Center = center;
            highlight.GradientOrigin = center;
        }

        private void ShowLoginOptions()
        {
            var menu = new ContextMenu { PlacementTarget = login };
            AddLoginOption(menu, "课堂派", "ketangpai");
            AddLoginOption(menu, "学习通", "chaoxing");
            menu.Items.Add(new Separator());
            AddLoginOption(menu, "登录两个平台", null);
            menu.IsOpen = true;
        }

        private void AddLoginOption(ContextMenu menu, string title, string key)
        {
            var item = new MenuItem { Header = title };
            item.Click += async delegate { await RunLogin(key); };
            menu.Items.Add(item);
        }

        private async void PanelKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F5) { e.Handled = true; await Refresh(); }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
            { e.Handled = true; search.Focus(); search.SelectAll(); }
            else if (e.Key == Key.Escape)
            {
                e.Handled = true;
                if (search.IsKeyboardFocused && search.Text.Length > 0) search.Clear();
                else Window.Hide();
            }
        }

        private void SetStatus(string text)
        {
            status.Text = text;
            status.ToolTip = text;
            UpdateWidgetActivity();
        }

        private string CacheStatus()
        {
            var warnings = (cache.platforms ?? new PlatformStatus[0])
                .Where(item => !String.IsNullOrWhiteSpace(item.message))
                .Select(item => item.label + " · " + item.message).ToArray();
            if (warnings.Length > 0) return String.Join("\n", warnings);
            DateTime date;
            if (DateTime.TryParse(cache.collectedAt, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out date))
                return "上次同步 " + date.ToLocalTime().ToString("M月d日 HH:mm");
            return HasSession ? "等待同步" : "首次使用需要在 Edge 登录";
        }

        internal async Task Refresh()
        {
            if (busy) return;
            if (!HasSession) { SetStatus("请先点「Edge 登录」连接课程平台"); return; }
            await Run("collect", null, "正在同步任务…");
        }

        private async Task RunLogin(string key)
        {
            if (busy || opening) return;
            if (await Run("login", key, "正在打开 Edge…") == 0) await Refresh();
        }

        private async Task<int> Run(string action, string argument, string starting)
        {
            var operation = ++operationNumber;
            busy = true;
            syncing = action == "collect";
            syncProgress = null;
            syncDetail = starting;
            refresh.IsEnabled = login.IsEnabled = false;
            if (syncing) notice.Start("正在连接 Edge…");
            else
            {
                var indicator = Control<ProgressBar>("Progress");
                indicator.IsIndeterminate = SystemParameters.ClientAreaAnimation;
                indicator.Visibility = Visibility.Visible;
                SetStatus(starting);
            }
            UpdateWidgetActivity();
            try
            {
                var result = await Worker.Run(action, text =>
                    Window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!busy || operationNumber != operation) return;
                        if (!syncing) { SetStatus(text); return; }
                        syncDetail = text;
                        notice.SetDetail(text.StartsWith("正在刷新", StringComparison.Ordinal) ? text.Substring(4) : text);
                        UpdateWidgetActivity();
                    })), argument, progress =>
                    Window.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!syncing || operationNumber != operation) return;
                        syncProgress = progress;
                        notice.SetProgress(progress);
                        UpdateWidgetActivity();
                    })));
                if (syncing)
                {
                    cache = Read<Cache>("tasks.json") ?? cache;
                    RenderList();
                    var message = result.ExitCode == 0 || result.ExitCode == 3 ? CacheStatus() : result.Status;
                    SetStatus(message);
                    if (result.ExitCode == 0)
                    {
                        var count = Tasks.Count(task => !done.Contains(task.id));
                        notice.Finish("同步完成", count + " 项待办", true);
                    }
                    else
                    {
                        var hasSuccess = result.ExitCode == 3 && (cache.platforms ?? new PlatformStatus[0]).Any(item => item.ok);
                        notice.Finish(hasSuccess ? "部分同步完成" : "同步未完成", message.Split('\n')[0], false);
                    }
                    if (Window.IsVisible && SystemParameters.ClientAreaAnimation)
                        list.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.76, 1, TimeSpan.FromMilliseconds(230)));
                }
                else SetStatus(result.Status);
                return result.ExitCode;
            }
            catch (Exception error)
            {
                SetStatus(error.Message);
                if (syncing) notice.Finish("同步未完成", error.Message, false);
                return 1;
            }
            finally
            {
                busy = false;
                syncing = false;
                syncProgress = null;
                refresh.IsEnabled = login.IsEnabled = true;
                Control<ProgressBar>("Progress").Visibility = Visibility.Collapsed;
                UpdateWidgetActivity();
            }
        }

        internal void Show()
        {
            if (!placed)
            {
                var area = SystemParameters.WorkArea;
                Window.Height = Math.Max(Window.MinHeight, Math.Min(Window.Height, area.Height - 20));
                Window.Left = area.Right - Window.Width - 10;
                Window.Top = area.Top + 10;
                placed = true;
            }
            if (!Window.IsVisible)
            {
                Window.Show();
                if (SystemParameters.ClientAreaAnimation)
                    Window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.65, 1, TimeSpan.FromMilliseconds(140)));
            }
            Window.Activate();
        }

        private void SetWallpaperPolling()
        {
            if (followWallpaperEngine)
            {
                wallpaperClock.Start();
                Window.Dispatcher.BeginInvoke(new Action(async () => await UpdateTheme(false)), DispatcherPriority.Background);
            }
            else wallpaperClock.Stop();
        }

        private void PreferencesChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.Desktop && e.Category != UserPreferenceCategory.Color &&
                e.Category != UserPreferenceCategory.Accessibility &&
                e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.VisualStyle) return;
            Window.Dispatcher.BeginInvoke(new Action(async () => await UpdateTheme(true)), DispatcherPriority.Background);
        }

        private async Task UpdateTheme(bool force)
        {
            if (exiting || (!force && (!followWallpaperEngine || readingTheme))) return;
            var request = ++themeRequest;
            readingTheme = true;
            try
            {
                var current = followWallpaperEngine ? await Task.Run(() => wallpaperEngine.Read()) : null;
                if (exiting || request != themeRequest || (!force && current == wallpaperEngineColor)) return;
                var updated = await Task.Run(() => Theme.Read(current));
                if (exiting || request != themeRequest) return;
                wallpaperEngineColor = current;
                theme = updated;
                ApplyAppearance();
            }
            catch (Exception) { }
            finally
            {
                if (request == themeRequest) readingTheme = false;
            }
        }

        private void Exit()
        {
            exiting = true;
            SystemEvents.UserPreferenceChanged -= PreferencesChanged;
            clock.Stop();
            wallpaperClock.Stop();
            if (widget != null) widget.Close();
            if (tray != null) { tray.Visible = false; tray.ContextMenuStrip.Dispose(); tray.Icon.Dispose(); tray.Dispose(); }
            Application.Current.Shutdown();
        }
    }

    internal static class Program
    {
        [STAThread]
        internal static int Main(string[] args)
        {
            try
            {
                if (args.Contains("--enable-startup")) { Startup.Set(true); return 0; }
                if (args.Contains("--disable-startup")) { Startup.Set(false); return 0; }
                if (args.Contains("--startup-status")) return Startup.Enabled ? 0 : 1;
                using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CourseTaskPanel.Show"))
                using (var mutex = new Mutex(false, @"Local\CourseTaskPanel.Instance"))
                {
                    bool owned;
                    try { owned = mutex.WaitOne(0); } catch (AbandonedMutexException) { owned = true; }
                    var atStartup = args.Contains("--startup");
                    if (!owned)
                    {
                        if (!atStartup) signal.Set();
                        return 0;
                    }
                    try
                    {
                        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                        var panel = new Panel();
                        var wait = ThreadPool.RegisterWaitForSingleObject(signal, delegate
                        { app.Dispatcher.BeginInvoke(new Action(panel.Show)); }, null, Timeout.Infinite, false);
                        if (!atStartup) panel.Show();
                        app.Dispatcher.BeginInvoke(new Action(async () => await panel.Refresh()), DispatcherPriority.Background);
                        var exit = app.Run();
                        wait.Unregister(null);
                        return exit;
                    }
                    finally { mutex.ReleaseMutex(); }
                }
            }
            catch (Exception error)
            {
                if (args.Length == 0) MessageBox.Show(error.Message, "课程任务面板", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }
    }
}
