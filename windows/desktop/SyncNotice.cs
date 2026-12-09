using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace CourseTaskPanel
{
    internal static class SyncMeter
    {
        internal static void Set(ProgressBar bar, SyncProgress progress, bool showMotion)
        {
            bool known = progress != null && progress.total > 0;
            double value = known ? Math.Max(0, Math.Min(100, 100.0 * progress.completed / progress.total)) : 0;
            Apply(bar, value, !known, showMotion);
        }

        internal static void Apply(ProgressBar bar, double value, bool indeterminate, bool showMotion)
        {
            var motion = showMotion && SystemParameters.ClientAreaAnimation;
            var from = bar.IsIndeterminate ? 0 : bar.Value;
            bar.IsIndeterminate = indeterminate && motion;
            bar.BeginAnimation(RangeBase.ValueProperty, null);
            bar.Value = value;
            if (!indeterminate && motion && Math.Abs(value - from) >= 1)
                bar.BeginAnimation(RangeBase.ValueProperty, new DoubleAnimation(from, value, TimeSpan.FromMilliseconds(240))
                {
                    FillBehavior = FillBehavior.Stop,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                });
        }
    }

    internal sealed class SyncNotice
    {
        private readonly Window window;
        private readonly Border card;
        private readonly TextBlock title;
        private readonly TextBlock detail;
        private readonly TextBlock glyph;
        private readonly RotateTransform spin;
        private readonly TranslateTransform offset;
        private readonly ProgressBar meter;
        private readonly DispatcherTimer dismissal;
        private int generation;

        internal SyncNotice(Window window)
        {
            this.window = window;
            card = (Border)window.FindName("SyncNotice");
            title = (TextBlock)window.FindName("SyncTitle");
            detail = (TextBlock)window.FindName("SyncDetail");
            glyph = (TextBlock)window.FindName("SyncGlyph");
            spin = (RotateTransform)glyph.RenderTransform;
            offset = (TranslateTransform)card.RenderTransform;
            meter = (ProgressBar)window.FindName("SyncMeter");
            dismissal = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.8) };
            dismissal.Tick += delegate
            {
                dismissal.Stop();
                if (!window.IsVisible || !SystemParameters.ClientAreaAnimation)
                {
                    card.Visibility = Visibility.Collapsed;
                    return;
                }
                var current = generation;
                var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(160));
                fade.Completed += delegate
                {
                    if (current == generation) card.Visibility = Visibility.Collapsed;
                };
                card.BeginAnimation(UIElement.OpacityProperty, fade);
            };
        }

        internal void Start(string message)
        {
            generation++;
            dismissal.Stop();
            card.BeginAnimation(UIElement.OpacityProperty, null);
            offset.BeginAnimation(TranslateTransform.YProperty, null);
            title.Text = "正在同步";
            glyph.Text = "↻";
            detail.Text = message;
            card.Visibility = Visibility.Visible;
            meter.Visibility = Visibility.Visible;
            SyncMeter.Set(meter, null, window.IsVisible);
            spin.BeginAnimation(RotateTransform.AngleProperty, null);
            if (SystemParameters.ClientAreaAnimation)
            {
                spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(1150))
                { RepeatBehavior = RepeatBehavior.Forever });
                card.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(165)));
                offset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-6, 0, TimeSpan.FromMilliseconds(165)));
            }
        }

        internal void SetDetail(string message)
        {
            detail.Text = message;
            detail.ToolTip = message;
        }

        internal void SetProgress(SyncProgress value)
        {
            SyncMeter.Set(meter, value, window.IsVisible);
        }

        internal void Finish(string headline, string message, bool success)
        {
            spin.BeginAnimation(RotateTransform.AngleProperty, null);
            title.Text = headline;
            glyph.Text = success ? "✓" : "!";
            SetDetail(message);
            meter.Visibility = success ? Visibility.Visible : Visibility.Collapsed;
            SyncMeter.Apply(meter, success ? 100 : 0, false, window.IsVisible);
            dismissal.Start();
        }
    }
}
