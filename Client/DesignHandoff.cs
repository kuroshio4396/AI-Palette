using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Palette {
    internal enum DesignTool { Paint, Photoshop }

    internal sealed class HandoffTarget {
        internal readonly DesignTool Tool;
        internal readonly string ExePath;
        internal readonly Guid ClassId;
        readonly string label;

        internal HandoffTarget(DesignTool tool, string label, string path, Guid classId) {
            Tool = tool; this.label = label; ExePath = path; ClassId = classId;
        }
        public override string ToString() { return label; }
    }

    internal static class DesignHandoff {
        internal static readonly string[] Guides = {
            "在画图画布上按 Ctrl+V 放置纯色色块，再用「颜色选取器」点色块中心。取色后可撤销粘贴。",
            "直接设置所选 Photoshop 的前景色。也可在拾色器的 # 输入框粘贴六位色号。"
        };

        internal static string Code(Swatch color) {
            return string.Format(CultureInfo.InvariantCulture, "{0:X2}{1:X2}{2:X2}", color.rgb[0], color.rgb[1], color.rgb[2]);
        }

        internal static Bitmap Tile(Swatch color) {
            var bitmap = new Bitmap(64, 64, PixelFormat.Format24bppRgb);
            using (var canvas = Graphics.FromImage(bitmap))
                canvas.Clear(Color.FromArgb(color.rgb[0], color.rgb[1], color.rgb[2]));
            return bitmap;
        }

        internal static void Copy(DesignTool tool, Swatch color) {
            Forms.Clipboard.SetDataObject(ClipboardData(tool, color), true, 5, 80);
        }

        internal static Forms.DataObject ClipboardData(DesignTool tool, Swatch color) {
            var data = new Forms.DataObject();
            if (tool != DesignTool.Paint) {
                data.SetText(Code(color), Forms.TextDataFormat.UnicodeText);
                return data;
            }
            // CF_DIB has a BITMAPINFOHEADER and pixels, but no 14-byte BMP file header.
            using (var bitmap = Tile(color))
            using (var bmp = new MemoryStream()) {
                bitmap.Save(bmp, ImageFormat.Bmp);
                var dib = bmp.ToArray();
                data.SetData(Forms.DataFormats.Dib, false, new MemoryStream(dib.Skip(14).ToArray()));
                return data;
            }
        }

        static readonly Regex PhotoshopProgId = new Regex(@"^Photoshop\.Application(?:\.[0-9]+)*$", RegexOptions.IgnoreCase);
        static readonly Regex ServerCommand = new Regex(@"^\s*(?:""(?<path>[^""]+)""|(?<path>.+?\\Photoshop\.exe))(?=\s|$)", RegexOptions.IgnoreCase);

        internal static string ServerPath(string command) {
            var match = ServerCommand.Match(command ?? "");
            string path = match.Groups["path"].Value;
            if (!match.Success || !Path.IsPathRooted(path) ||
                !string.Equals(Path.GetFileName(path), "Photoshop.exe", StringComparison.OrdinalIgnoreCase)) return null;
            return Path.GetFullPath(path);
        }

        static string DefaultValue(RegistryKey parent, string subkey) {
            using (var key = parent.OpenSubKey(subkey)) return key == null ? null : key.GetValue("") as string;
        }

        internal static List<HandoffTarget> FindTargets() {
            var targets = new List<HandoffTarget>();
            string paint = Path.Combine(Environment.SystemDirectory, "mspaint.exe");
            targets.Add(new HandoffTarget(DesignTool.Paint, "Windows 画图", File.Exists(paint) ? paint : null, Guid.Empty));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var views = Environment.Is64BitOperatingSystem ? new[]{RegistryView.Registry64, RegistryView.Registry32} : new[]{RegistryView.Default};
            foreach (var view in views) {
                using (var classes = RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, view)) {
                    // Prefer the system default over aliases for the same installation.
                    var ids = classes.GetSubKeyNames().Where(id => PhotoshopProgId.IsMatch(id)).OrderBy(id => id.Length);
                    foreach (var id in ids) {
                        try {
                            Guid clsid;
                            if (!Guid.TryParse(DefaultValue(classes, id + @"\CLSID"), out clsid)) continue;
                            string server = DefaultValue(classes, @"CLSID\" + clsid.ToString("B") + @"\LocalServer32");
                            string path = ServerPath(server);
                            if (!File.Exists(path) || seen.Contains(path)) continue;
                            var file = FileVersionInfo.GetVersionInfo(path);
                            string name = string.IsNullOrWhiteSpace(file.ProductName) ? "Adobe Photoshop" : file.ProductName;
                            targets.Add(new HandoffTarget(DesignTool.Photoshop, (name + " " + file.ProductVersion).TrimEnd(), path, clsid));
                            seen.Add(path);
                        } catch (System.Security.SecurityException) { } catch (UnauthorizedAccessException) { }
                          catch (IOException) { } catch (ArgumentException) { } catch (NotSupportedException) { }
                    }
                }
            }
            if (targets.Count == 1)
                targets.Add(new HandoffTarget(DesignTool.Photoshop, "Photoshop（手动粘贴）", null, Guid.Empty));
            return targets;
        }

        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr handle);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr handle);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr handle, int show);
        [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr handle);

        internal static string Open(DesignTool tool, string path) {
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path))) {
                using (process) {
                    try {
                        var window = process.MainWindowHandle;
                        if (window == IntPtr.Zero) continue;
                        string running = process.MainModule.FileName;
                        if (!string.Equals(running, path, StringComparison.OrdinalIgnoreCase)) continue;
                        if (IsIconic(window)) ShowWindowAsync(window, 9);
                        var popup = GetLastActivePopup(window);
                        return SetForegroundWindow(popup == IntPtr.Zero ? window : popup) ? "已切换到目标窗口。" : "请从任务栏切换到目标窗口。";
                    } catch (System.ComponentModel.Win32Exception) { } catch (InvalidOperationException) { }
                }
            }
            if (tool == DesignTool.Photoshop) return "可从任务栏进入 Photoshop。";
            using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) })) { }
            return "已请求启动软件。";
        }

        static void Release(object value) {
            if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
        }
        // COM activation and startup can take time on a cold launch. Keep the palette responsive.
        internal static Task<string> SetForegroundAsync(HandoffTarget target, Swatch color) {
            string hex = Code(color);
            var result = new TaskCompletionSource<string>();
            var thread = new Thread(delegate() {
                object app = null;
                try {
                    var type = Type.GetTypeFromCLSID(target.ClassId, true);
                    app = Activator.CreateInstance(type);
                    var directory = (string)type.InvokeMember("Path", BindingFlags.GetProperty, null, app, null);
                    if (!string.Equals(Path.GetFullPath(Path.Combine(directory, "Photoshop.exe")), target.ExePath, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("当前 COM 接口属于另一套 Photoshop 安装。");
                    string version = Convert.ToString(type.InvokeMember("Version", BindingFlags.GetProperty, null, app, null));
                    string script = "(function(){var c=new SolidColor();c.rgb.hexValue='" + hex +
                        "';app.foregroundColor=c;return app.foregroundColor.rgb.hexValue;})()";
                    var read = Convert.ToString(type.InvokeMember("DoJavaScript", BindingFlags.InvokeMethod, null, app,
                        new object[]{script, Type.Missing, Type.Missing}), CultureInfo.InvariantCulture);
                    if (!string.Equals(read, hex, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Photoshop 回读的前景色为 #" + read + "。");
                    result.SetResult("已设置 Photoshop " + version + " 的前景色，回读为 #" + hex + "。");
                } catch (Exception ex) { result.SetException(ex.GetBaseException()); }
                finally { Release(app); }
            });
            thread.IsBackground = true;
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return result.Task;
        }
    }
}
