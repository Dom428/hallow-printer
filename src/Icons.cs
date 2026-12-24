// Hallow Printer - Font Awesome icons (path data in Icons.g.cs). Buttons get their icon from their label,
// so a label that changes ("Pause history" -> "Resume history") changes its icon too.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace HallowPrinter
{
    public static partial class Icons
    {
        static readonly Dictionary<string, Geometry> cache = new Dictionary<string, Geometry>();

        // exact label -> icon
        static readonly Dictionary<string, string> Labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            { "Cancel", "xmark" }, { "x", "xmark" }, { "Close", "xmark" }, { "OK", "check" }, { "Settings", "gear" }, { "Check for updates", "arrows-rotate" },
            { "Check now", "arrows-rotate" }, { "Checking...", "spinner" }, { "Look again", "arrows-rotate" }, { "Crash reports", "folder-open" }, { "Not now", "xmark" },
            { "Install now", "download" }, { "Install the update", "download" }, { "Make default", "star" }, { "Test page", "print" }, { "Print it", "print" },
            { "Fix offline", "wrench" }, { "Fix...", "wrench" }, { "Scan", "image" }, { "Scan another page", "plus" }, { "Scanning...", "spinner" }, { "Save", "floppy-disk" },
            { "Start over", "rotate-left" }, { "Cancel job", "xmark" }, { "Cancel all", "xmark" }, { "Pause", "pause" }, { "Resume", "play" }, { "Pause printer", "pause" },
            { "Resume printer", "play" }, { "Restart the Print Spooler", "power-off" }, { "Restart it", "power-off" }, { "Clear stuck jobs", "broom" }, { "Clear them", "broom" },
            { "Change folder...", "folder-open" }, { "Open folder", "folder-open" }, { "Show in folder", "folder-open" }, { "Tidy the name", "pen" }, { "Rename it", "pen" },
            { "Keep both", "xmark" }, { "Keep it", "xmark" }, { "Keep them", "xmark" }, { "Point it there", "network-wired" }, { "Turn it off", "check" },
            { "Put it back", "rotate-left" }, { "Scan again", "arrows-rotate" }, { "Saving...", "spinner" }, { "Drop them and quit", "trash-can" }, { "Go back", "xmark" },   // 1.6
            // 1.1
            { "Move earlier", "chevron-left" }, { "Move later", "chevron-right" }, { "Turn right", "arrow-rotate-right" }, { "Turn left", "arrow-rotate-left" }, { "Crop", "crop-simple" },
            { "Crop to the page", "crop-simple" }, { "No crop", "xmark" }, { "Done", "check" }, { "Previous page", "chevron-left" }, { "Next page", "chevron-right" },
            { "Print", "print" }, { "Print...", "print" }, { "Print the fronts", "print" }, { "Print the backs", "print" }, { "Print them", "print" }, { "Choose a file...", "folder-open" },
            { "Skip the backs", "xmark" }, { "Tidy up printers", "broom" }, { "Clear", "broom" }, { "Clear it", "broom" }, { "Forget it", "trash-can" },
            { "Forget the ink history...", "clock-rotate-left" }, { "Clear the print history...", "clock-rotate-left" }, { "Scan the feeder", "layer-group" }, { "Scan more from the feeder", "plus" }, { "Keep them all", "xmark" },
        };
        static readonly string[][] Prefixes = { new[] { "Clean up", "broom" }, new[] { "Print ", "print" }, new[] { "Remove", "trash-can" }, new[] { "Save ", "floppy-disk" }, new[] { "Point Windows at", "network-wired" }, new[] { "Queue", "list" }, new[] { "Turn off", "check" }, new[] { "Open ", "arrow-up-right-from-square" } };
        public static string ForLabel(string label)
        {
            if (string.IsNullOrEmpty(label)) return null;
            string n; if (Labels.TryGetValue(label.Trim(), out n)) return n;
            foreach (var p in Prefixes) if (label.StartsWith(p[0], StringComparison.OrdinalIgnoreCase)) return p[1];
            return null;
        }
        public static bool Has(string name) { return name != null && Data.ContainsKey(name); }

        public static Geometry Get(string name)
        {
            if (name == null) return null;
            Geometry g;
            if (!cache.TryGetValue(name, out g))
            {
                string d; if (!Data.TryGetValue(name, out d)) return null;
                g = Geometry.Parse(d); g.Freeze(); cache[name] = g;
            }
            return g;
        }

        // A standalone icon.
        public static FrameworkElement Make(string name, double size, Brush fill)
        {
            return new Path { Data = Get(name), Fill = fill, Stretch = Stretch.Uniform, Width = size, Height = size, SnapsToDevicePixels = true };
        }
        // Icon + text for places that aren't styled buttons.
        public static FrameworkElement WithText(string name, string text, double size, Brush fill)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var ic = Make(name, size, fill); ic.Margin = new Thickness(0, 0, 7, 0); ic.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(ic); sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }
    }

    // Used by the button styles in Theme.xaml.
    public class IconConv : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) { return Icons.Get(Icons.ForLabel(v as string)); }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) { throw new NotSupportedException(); }
    }
    public class IconVis : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) { return Icons.ForLabel(v as string) != null ? Visibility.Visible : Visibility.Collapsed; }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) { throw new NotSupportedException(); }
    }
    public class IconGap : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) { var s = v as string; return s != null && s.Length > 1 ? new Thickness(0, 0, 7, 0) : new Thickness(0); }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) { throw new NotSupportedException(); }
    }
    public class LabelVis : IValueConverter
    {
        public object Convert(object v, Type t, object p, CultureInfo c) { var s = v as string; return s != null && s.Length == 1 && Icons.ForLabel(s) != null ? Visibility.Collapsed : Visibility.Visible; }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) { throw new NotSupportedException(); }
    }
}
