using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media.Animation;

namespace CourseTaskPanel
{
    internal sealed class DesktopWidget
    {
        internal readonly Window Window;
        private readonly Button refresh;
        private readonly ProgressBar meter;
        private readonly TextBlock status;
        private readonly TextBlock count;
        private readonly TextBlock empty;
        private readonly ItemsControl items;
        private bool placed;
        private bool closing;

        internal DesktopWidget(Func<Task> onRefresh, Func<CourseTask, Task> open, Action showPanel, Action hide)
        {
            using (var stream = typeof(DesktopWidget).Assembly.GetManifestResourceStream("CourseTaskPanel.Widget.xaml"))
                Window = (Window)XamlReader.Load(stream);
            refresh = (Button)Window.FindName("WidgetRefresh");
            meter = (ProgressBar)Window.FindName("WidgetProgress");
            status = (TextBlock)Window.FindName("WidgetStatus");
            count = (TextBlock)Window.FindName("WidgetCount");
            empty = (TextBlock)Window.FindName("WidgetEmpty");
            items = (ItemsControl)Window.FindName("WidgetTasks");
            ((FrameworkElement)Window.FindName("WidgetTitleBar")).MouseLeftButtonDown += delegate
            {
                try { Window.DragMove(); } catch (InvalidOperationException) { }
            };
            ((Button)Window.FindName("WidgetClose")).Click += delegate { hide(); };
            ((Button)Window.FindName("WidgetOpenPanel")).Click += delegate { showPanel(); };
            refresh.Click += async delegate { await onRefresh(); };
            items.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(async (sender, args) =>
            {
                var button = args.OriginalSource as Button;
                var row = button == null ? null : button.DataContext as TaskRow;
                if (row != null) await open(row.Task);
            }));
            Window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs args)
            {
                if (closing) return;
                args.Cancel = true;
                hide();
            };
        }

        internal void ApplyTheme(Theme theme, bool glass)
        {
            var acrylic = GlassBackdrop.Apply(Window, glass && theme.CanBlend, theme.Dark);
            theme.Apply(Window.Resources, glass && !SystemParameters.HighContrast, acrylic);
        }

        internal void UpdateTasks(IList<TaskRow> rows, bool connected)
        {
            items.ItemsSource = rows.Take(3).ToArray();
            count.Text = rows.Count + " 项";
            empty.Text = connected ? "暂时没有待办" : "在任务面板登录后，这里会显示待办。";
            empty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        internal void SetActivity(string message, bool busy, bool syncing, SyncProgress progress)
        {
            status.Text = (message ?? "").Replace("\r", "").Replace("\n", " · ");
            status.ToolTip = message;
            refresh.IsEnabled = !busy;
            meter.Visibility = syncing ? Visibility.Visible : Visibility.Collapsed;
            SyncMeter.Set(meter, progress, syncing && Window.IsVisible);
        }

        internal void Show()
        {
            if (Window.IsVisible) return;
            var area = SystemParameters.WorkArea;
            if (!placed)
            {
                Window.Left = area.Right - Window.Width - 20;
                Window.Top = Math.Max(area.Top + 20, area.Bottom - 275);
            }
            Window.Show();
            if (!placed)
            {
                Window.Top = Math.Max(area.Top + 20, area.Bottom - Window.ActualHeight - 20);
                placed = true;
            }
            if (SystemParameters.ClientAreaAnimation)
                Window.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.80, 1, TimeSpan.FromMilliseconds(150)));
        }

        internal void Close()
        {
            closing = true;
            Window.Close();
        }
    }
}
