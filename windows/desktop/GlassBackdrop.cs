using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace CourseTaskPanel
{
    internal static class GlassBackdrop
    {
        private const int UseImmersiveDarkMode = 20;
        private const int WindowCornerPreference = 33;
        private const int BorderColor = 34;
        internal const int SystemBackdropType = 38;
        private const int NoBackdrop = 1;
        internal const int DesktopAcrylic = 3;
        private const int RoundedCorners = 2;
        private const int NoBorderColor = unchecked((int)0xFFFFFFFE);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);

        private static bool Set(IntPtr handle, int attribute, int value)
        {
            return DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int)) == 0;
        }

        internal static bool Apply(Window window, bool useGlass, bool dark)
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return false;
            var source = HwndSource.FromHwnd(handle);
            var chrome = WindowChrome.GetWindowChrome(window);
            if (source == null || source.CompositionTarget == null || chrome == null) return false;

            Set(handle, UseImmersiveDarkMode, dark ? 1 : 0);
            Set(handle, WindowCornerPreference, RoundedCorners);
            Set(handle, BorderColor, NoBorderColor);
            bool acrylic = useGlass && Set(handle, SystemBackdropType, DesktopAcrylic);
            if (!acrylic) Set(handle, SystemBackdropType, NoBackdrop);
            chrome.GlassFrameThickness = new Thickness(acrylic ? -1 : 0);
            source.CompositionTarget.BackgroundColor = acrylic ? Colors.Transparent : (dark ? Colors.Black : Colors.White);
            return acrylic;
        }
    }
}
