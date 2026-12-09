using System;

namespace Palette {
    // OKLab under D65. All consumers use the same three coordinates for a displayed sRGB sample.
    internal struct PerceptualColor {
        internal readonly double Lightness;
        readonly double a;
        readonly double b;

        PerceptualColor(double lightness, double a, double b) {
            Lightness = lightness;
            this.a = a;
            this.b = b;
        }

        static double Linear(int channel) {
            double encoded = channel / 255.0;
            return encoded <= 0.04045 ? encoded / 12.92 : Math.Pow((encoded + 0.055) / 1.055, 2.4);
        }

        internal static PerceptualColor FromRgb(int red, int green, int blue) {
            double r = Linear(red), g = Linear(green), b = Linear(blue);
            double l = Math.Pow(0.4122214708*r + 0.5363325363*g + 0.0514459929*b, 1.0/3);
            double m = Math.Pow(0.2119034982*r + 0.6806995451*g + 0.1073969566*b, 1.0/3);
            double s = Math.Pow(0.0883024619*r + 0.2817188376*g + 0.6299787005*b, 1.0/3);
            return new PerceptualColor(
                0.2104542553*l + 0.7936177850*m - 0.0040720468*s,
                1.9779984951*l - 2.4285922050*m + 0.4505937099*s,
                0.0259040371*l + 0.7827717662*m - 0.8086757660*s);
        }

        internal double DistanceSquared(PerceptualColor other) {
            double dl = Lightness - other.Lightness, da = a - other.a, db = b - other.b;
            return dl*dl + da*da + db*db;
        }

        // These boundaries define the app's browsing families. L is 0..1, C is OKLab chroma,
        // and hue is measured in degrees. The source palettes do not supply family labels.
        internal string Family() {
            double chroma = Math.Sqrt(a*a + b*b);
            if ((Lightness >= 0.955 && chroma <= 0.043) || (Lightness >= 0.90 && chroma <= 0.018))
                return "白";

            // Narrow the neutral region near black and white: navy and pale blush keep their hue.
            double grayLimit = Math.Min(0.036, Math.Min(0.10*Lightness, 0.018 + 0.12*(1-Lightness)));
            if (chroma <= grayLimit)
                return Lightness < 0.29 ? "黑" : "灰";

            double hue = (Math.Atan2(b,a)*180/Math.PI + 360) % 360;
            bool roseHue = hue >= 326 || hue < 40;
            bool palePeach = hue < 54 && chroma < 0.105;
            double warmth = hue < 54 ? Math.Min(1, Math.Max(0, (hue-10)/40)) : 0;
            if ((roseHue || palePeach) && Lightness >= 0.61 + 0.45*chroma + 0.10*warmth)
                return "粉";

            // Brown occupies the darker, less vivid part of the red-orange-yellow sector.
            if (hue >= 24 && hue < 99 && chroma < 0.056 + 0.005*(hue-24) && Lightness < 0.82 - 1.36*chroma)
                return "褐";
            if (hue < 30 || hue >= 350) return "红";
            if (hue < 44) return "赤";
            if (hue < 80) return "橙";
            if (hue < 95 + 17*Lightness) return "黄";
            if (hue < 176) return "绿";
            if (hue < 222) return "青";
            if (hue < 286) return "蓝";
            return "紫";
        }
    }
}
