using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Color = System.Windows.Media.Color;
using InterpolationMode = System.Drawing.Drawing2D.InterpolationMode;

namespace CourseTaskPanel
{
    internal sealed class Theme
    {
        private readonly Color seed;
        private readonly bool dark;
        private readonly bool transparencyEnabled;

        private Theme(Color seed, bool dark, bool transparencyEnabled)
        {
            this.seed = seed;
            this.dark = dark;
            this.transparencyEnabled = transparencyEnabled;
        }

        internal bool Dark { get { return dark; } }
        internal bool CanBlend { get { return transparencyEnabled && !SystemParameters.HighContrast; } }

        internal static Theme Read(Color? wallpaperEngineColor = null)
        {
            var seed = SystemParameters.WindowGlassColor;
            if (seed.A == 0) seed = Color.FromRgb(91, 112, 170);
            var theme = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1);
            var transparency = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "EnableTransparency", 1);
            var wallpaper = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", "") as string;
            var extracted = wallpaperEngineColor ?? WallpaperColor(wallpaper);
            return new Theme(extracted ?? seed, theme is int && (int)theme == 0, !(transparency is int) || (int)transparency != 0);
        }

        internal static Color? WallpaperColor(string file)
        {
            if (String.IsNullOrWhiteSpace(file) || !File.Exists(file)) return null;
            try
            {
                using (var image = Image.FromFile(file))
                using (var sample = new Bitmap(54, 54))
                {
                    using (var graphics = Graphics.FromImage(sample))
                    {
                        graphics.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        graphics.DrawImage(image, 0, 0, sample.Width, sample.Height);
                    }
                    var weights = new double[24];
                    var red = new double[24];
                    var green = new double[24];
                    var blue = new double[24];
                    for (var y = 0; y < sample.Height; y++)
                    for (var x = 0; x < sample.Width; x++)
                    {
                        var pixel = sample.GetPixel(x, y);
                        if (pixel.A < 128) continue;
                        var lightness = pixel.GetBrightness();
                        var saturation = pixel.GetSaturation();
                        if (lightness < 0.13 || lightness > 0.88 || saturation < 0.17) continue;
                        var bucket = ((int)(pixel.GetHue() / 15 + 0.5)) % weights.Length;
                        var weight = saturation * (1 - Math.Abs(lightness - 0.5));
                        weights[bucket] += weight;
                        red[bucket] += pixel.R * weight;
                        green[bucket] += pixel.G * weight;
                        blue[bucket] += pixel.B * weight;
                    }
                    int best = Enumerable.Range(0, weights.Length).OrderByDescending(index => weights[index]).First();
                    if (weights[best] < 5) return null;
                    return Color.FromRgb((byte)(red[best] / weights[best]), (byte)(green[best] / weights[best]),
                        (byte)(blue[best] / weights[best]));
                }
            }
            catch (ArgumentException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (System.Runtime.InteropServices.ExternalException) { return null; }
        }

        private static Color Mix(Color basis, Color color, double weight)
        {
            return Color.FromRgb((byte)Math.Round(basis.R * (1 - weight) + color.R * weight),
                (byte)Math.Round(basis.G * (1 - weight) + color.G * weight),
                (byte)Math.Round(basis.B * (1 - weight) + color.B * weight));
        }

        internal void Apply(ResourceDictionary resources, bool glass, bool acrylic)
        {
            var accent = dark ? Mix(Colors.White, seed, 0.40) : Mix(Color.FromRgb(26, 34, 52), seed, 0.53);
            var backdrop = dark ? Mix(Color.FromRgb(21, 23, 28), seed, 0.11) : Mix(Colors.White, seed, 0.065);
            var surface = dark ? Mix(Color.FromRgb(33, 35, 40), seed, 0.12) : Mix(Colors.White, seed, 0.02);
            var tint = dark ? Mix(Color.FromRgb(33, 35, 41), seed, 0.25) : Mix(Colors.White, seed, 0.15);
            var selected = dark ? Mix(Color.FromRgb(32, 33, 39), seed, 0.43) : Mix(Colors.White, seed, 0.28);
            var stroke = dark ? Mix(Color.FromRgb(48, 51, 61), seed, 0.25) : Mix(Colors.White, seed, 0.22);
            Set(resources, "Backdrop", backdrop);
            Set(resources, "Surface", surface);
            Set(resources, "Tint", tint);
            Set(resources, "Selected", selected);
            Set(resources, "Stroke", stroke);
            Set(resources, "FrameStroke", stroke);
            Set(resources, "ControlStroke", stroke);
            Set(resources, "ControlSurface", surface);
            Set(resources, "GlassSpecular", Colors.Transparent);
            Set(resources, "Ink", dark ? Mix(Colors.White, seed, 0.11) : Mix(Color.FromRgb(16, 23, 37), seed, 0.16));
            Set(resources, "Subtle", dark ? Mix(Colors.White, seed, 0.30) : Mix(Color.FromRgb(44, 50, 63), seed, 0.31));
            Set(resources, "Accent", accent);
            Set(resources, "OnAccent", dark ? Color.FromRgb(18, 21, 28) : Colors.White);
            Set(resources, "Urgent", dark ? Color.FromRgb(255, 172, 160) : Color.FromRgb(157, 52, 45));
            Set(resources, "Hover", Color.FromArgb(43, seed.R, seed.G, seed.B));
            resources["ControlRadius"] = new CornerRadius(glass ? 18 : 12);
            resources["ChipRadius"] = new CornerRadius(glass ? 16 : 10);
            resources["CardRadius"] = new CornerRadius(glass ? 18 : 14);
            if (!glass) return;

            var reflected = Mix(backdrop, seed, dark ? 0.36 : 0.19);
            var backdropEnd = Mix(backdrop, seed, dark ? 0.17 : 0.10);
            resources["Backdrop"] = Gradient(
                WithAlpha(reflected, acrylic ? (byte)139 : (byte)255),
                WithAlpha(backdrop, acrylic ? (byte)116 : (byte)255),
                WithAlpha(backdropEnd, acrylic ? (byte)179 : (byte)255));
            resources["FrameStroke"] = Gradient(WithAlpha(Colors.White, dark ? (byte)108 : (byte)238),
                WithAlpha(seed, dark ? (byte)103 : (byte)80), WithAlpha(Colors.White, dark ? (byte)52 : (byte)172));
            resources["ControlStroke"] = Gradient(WithAlpha(Colors.White, dark ? (byte)105 : (byte)230),
                WithAlpha(seed, dark ? (byte)108 : (byte)76), WithAlpha(Colors.White, dark ? (byte)44 : (byte)152));
            resources["ControlSurface"] = Gradient(WithAlpha(surface, acrylic ? (byte)205 : (byte)249),
                WithAlpha(surface, acrylic ? (byte)153 : (byte)210), WithAlpha(tint, acrylic ? (byte)148 : (byte)223));
            Set(resources, "Surface", WithAlpha(surface, acrylic ? (byte)170 : (byte)230));
            Set(resources, "Tint", WithAlpha(tint, acrylic ? (byte)170 : (byte)236));
            Set(resources, "Selected", WithAlpha(selected, acrylic ? (byte)193 : (byte)244));
            Set(resources, "Stroke", dark ? WithAlpha(Colors.White, 48) : WithAlpha(seed, 64));
            resources["GlassSpecular"] = new RadialGradientBrush(
                WithAlpha(Colors.White, dark ? (byte)29 : (byte)120), WithAlpha(Colors.White, 0))
            {
                Center = new System.Windows.Point(0.29, 0.10),
                GradientOrigin = new System.Windows.Point(0.29, 0.10),
                RadiusX = 0.70,
                RadiusY = 0.90,
            };
        }

        private static LinearGradientBrush Gradient(Color start, Color middle, Color end)
        {
            var brush = new LinearGradientBrush { StartPoint = new System.Windows.Point(0, 0), EndPoint = new System.Windows.Point(1, 1) };
            brush.GradientStops.Add(new GradientStop(start, 0));
            brush.GradientStops.Add(new GradientStop(middle, 0.46));
            brush.GradientStops.Add(new GradientStop(end, 1));
            brush.Freeze();
            return brush;
        }

        private static Color WithAlpha(Color color, byte alpha)
        {
            return Color.FromArgb(alpha, color.R, color.G, color.B);
        }

        private static void Set(ResourceDictionary resources, string key, Color colour)
        {
            var brush = new SolidColorBrush(colour);
            brush.Freeze();
            resources[key] = brush;
        }
    }
}
