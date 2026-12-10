using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Palette {
    // 色阶色值在色卡、色带和详情里会被反复使用，这里统一缓存冻结画刷。
    internal static class Paint {
        static readonly Dictionary<string, SolidColorBrush> Cache = new Dictionary<string, SolidColorBrush>(StringComparer.OrdinalIgnoreCase);
        internal static SolidColorBrush Brush(string hex) {
            if (string.IsNullOrEmpty(hex)) return Brushes.Transparent;
            SolidColorBrush brush;
            if (Cache.TryGetValue(hex, out brush)) return brush;
            try {
                brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                brush.Freeze();
            } catch { brush = Brushes.Transparent; }
            Cache[hex] = brush;
            return brush;
        }
    }

    // int[] 通道值 → "247, 232, 170"，供色卡悬浮层与详情核对 RGB / CMYK。
    internal sealed class ChannelsConverter : IValueConverter {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
            var channels = value as int[];
            return channels == null ? "" : string.Join(", ", channels);
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return Binding.DoNothing; }
    }

    // int[] + 通道序号 → 单个通道值，填进 C/M/Y/K 圆环中心。
    internal sealed class ChannelValueConverter : IValueConverter {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
            var channels = value as int[];
            int index;
            if (channels == null || !int.TryParse(parameter as string, out index) || index < 0 || index >= channels.Length) return "";
            return channels[index].ToString(CultureInfo.InvariantCulture);
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return Binding.DoNothing; }
    }

    // int[] + 通道序号 → 该通道占比的圆弧（自 12 点方向顺时针），与参考站点的进度环一致。
    // 参数形如 "0" 或 "0|24|4"（序号|直径|线宽），紧凑色卡用更小的环。
    internal sealed class RingConverter : IValueConverter {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
            var channels = value as int[];
            var parts = (parameter as string ?? "").Split('|');
            int index;
            double size = 30, stroke = 5;
            if (channels == null || !int.TryParse(parts[0], out index) || index < 0 || index >= channels.Length) return Geometry.Empty;
            if (parts.Length > 1) double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out size);
            if (parts.Length > 2) double.TryParse(parts[2], NumberStyles.Any, CultureInfo.InvariantCulture, out stroke);
            double percent = Math.Max(0, Math.Min(100, channels[index]));
            if (percent <= 0) return Geometry.Empty;
            double radius = (size - stroke) / 2, center = size / 2;
            var geometry = new StreamGeometry();
            using (var context = geometry.Open()) {
                if (percent >= 100) {
                    context.BeginFigure(new Point(center, center - radius), false, true);
                    context.ArcTo(new Point(center, center + radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
                    context.ArcTo(new Point(center, center - radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
                } else {
                    double angle = percent / 100 * 2 * Math.PI;
                    var end = new Point(center + radius * Math.Sin(angle), center - radius * Math.Cos(angle));
                    context.BeginFigure(new Point(center, center - radius), false, false);
                    context.ArcTo(end, new Size(radius, radius), 0, percent > 50, SweepDirection.Clockwise, true, false);
                }
            }
            geometry.Freeze();
            return geometry;
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return Binding.DoNothing; }
    }

    // 可用宽度 + 单张最小宽度 → 网格列数，窗口变宽时自动多排几列。
    internal sealed class ColumnsConverter : IValueConverter {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
            double width = value is double ? (double)value : 0;
            double min;
            if (!double.TryParse(parameter as string, NumberStyles.Any, CultureInfo.InvariantCulture, out min) || min <= 0) min = 200;
            return Math.Max(1, (int)Math.Floor(width / min));
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return Binding.DoNothing; }
    }

    // Dictionary<string,string> + 档位 → 该档色阶的真实色样，用于色卡底部的色阶条。
    internal sealed class ShadeBrushConverter : IValueConverter {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
            var shades = value as IDictionary<string, string>;
            string level = parameter as string;
            string hex;
            if (shades == null || level == null || !shades.TryGetValue(level, out hex)) return Brushes.Transparent;
            return Paint.Brush(hex);
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return Binding.DoNothing; }
    }

    // Swatch → 色卡上的花卉：拼音色（中国传统色）用牡丹，罗马音色（日本传统色）用樱。
    internal sealed class FlowerConverter : IValueConverter {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
            return Flowers.For(value as Swatch);
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return Binding.DoNothing; }
    }

    // 命中说明里的第一个 #RRGGBB → 命中色阶的真实色样；没有色值时返回透明。
    internal sealed class HitChipConverter : IValueConverter {
        static readonly Regex Hex = new Regex(@"#[0-9a-fA-F]{6}");
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
            var why = value as string;
            if (string.IsNullOrEmpty(why)) return Brushes.Transparent;
            var hit = Hex.Match(why);
            return hit.Success ? Paint.Brush(hit.Value) : Brushes.Transparent;
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return Binding.DoNothing; }
    }

    // 命中说明里没有色值时（色名、拼音、通道命中），不显示命中色样，避免出现空方框。
    internal sealed class HitChipVisibleConverter : IValueConverter {
        static readonly Regex Hex = new Regex(@"#[0-9a-fA-F]{6}");
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) {
            var why = value as string;
            return !string.IsNullOrEmpty(why) && Hex.IsMatch(why) ? Visibility.Visible : Visibility.Collapsed;
        }
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) { return Binding.DoNothing; }
    }

    // values[0]=候选色 id，values[1]=列表 Tag（最近一次确认色 id）→ 是否显示「已选」印记。
    internal sealed class MarkConverter : IMultiValueConverter {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) {
            if (values == null || values.Length < 2) return Visibility.Collapsed;
            var id = values[0] as string;
            var picked = values[1] as string;
            return id != null && picked != null && string.Equals(id, picked, StringComparison.Ordinal)
                ? Visibility.Visible : Visibility.Collapsed;
        }
        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) { return null; }
    }

    // 主题切换会清空合并字典，这里单独提供一份转换器资源，由 SetTheme 重新并入。
    internal static class ConverterResources {
        internal static readonly ResourceDictionary All = Build();
        static ResourceDictionary Build() {
            var dictionary = new ResourceDictionary();
            dictionary["Channels"] = new ChannelsConverter();
            dictionary["ChannelValue"] = new ChannelValueConverter();
            dictionary["Ring"] = new RingConverter();
            dictionary["Columns"] = new ColumnsConverter();
            dictionary["ShadeBrush"] = new ShadeBrushConverter();
            dictionary["Flower"] = new FlowerConverter();
            dictionary["HitChip"] = new HitChipConverter();
            dictionary["HitChipVisible"] = new HitChipVisibleConverter();
            dictionary["Mark"] = new MarkConverter();
            return dictionary;
        }
    }
}
