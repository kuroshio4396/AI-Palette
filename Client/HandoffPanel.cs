using System;
using System.Drawing.Imaging;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Palette {
    internal sealed class HandoffPanel {
        internal readonly Window Window = (Window)UI.Load("Handoff.xaml");
        readonly ComboBox target;
        readonly Button send, copy;
        readonly TextBlock status;
        Swatch selected;
        bool pending, closing;
        HandoffTarget Destination { get { return (HandoffTarget)target.SelectedItem; } }

        internal HandoffPanel() {
            target = (ComboBox)Window.FindName("Target");
            send = (Button)Window.FindName("Send");
            copy = (Button)Window.FindName("Copy");
            status = (TextBlock)Window.FindName("Status");
            target.ItemsSource = DesignHandoff.FindTargets();
            target.SelectionChanged += delegate { Refresh(); };
            target.SelectedIndex = 0;
            send.Click += delegate { Send(); };
            copy.Click += delegate {
                try { CopySelection(); } catch (Exception ex) { status.Text = "复制失败。" + ex.Message; }
            };
            ((Button)Window.FindName("Export")).Click += delegate { Export(); };
            Window.PreviewKeyDown += delegate(object s, KeyEventArgs e) {
                if (e.Key == Key.Escape && !target.IsDropDownOpen) { Window.Hide(); e.Handled = true; }
            };
            Window.Closing += delegate(object s, System.ComponentModel.CancelEventArgs e) {
                if (!closing) { e.Cancel = true; Window.Hide(); }
            };
        }

        internal void Select(Swatch color) {
            if (color == selected) return;
            selected = color;
            ((Border)Window.FindName("Sample")).Background = color.Brush;
            ((TextBlock)Window.FindName("ColorName")).Text = color.name;
            ((TextBlock)Window.FindName("Hex")).Text = color.hex.ToUpperInvariant();
            Refresh();
        }

        void Refresh() {
            var destination = Destination;
            if (destination == null) return;
            bool ps = destination.Tool == DesignTool.Photoshop;
            bool manual = ps && destination.ExePath == null;
            ((TextBlock)Window.FindName("Guide")).Text = manual ? "未检测到可用的 Photoshop 自动化接口。点「复制色号」，在拾色器的 # 栏粘贴。" : DesignHandoff.Guides[(int)destination.Tool];
            send.Content = ps ? "设置前景色" : "复制并切换";
            send.IsEnabled = !manual && (!pending || !ps);
            copy.Content = destination.Tool == DesignTool.Paint ? "复制色块" : "复制色号";
            status.Text = pending && ps ? "正在等待 Photoshop 响应…" : "";
        }

        string CopySelection() {
            DesignHandoff.Copy(Destination.Tool, selected);
            status.Text = Destination.Tool == DesignTool.Paint ? "已复制 64 × 64 纯色色块。" : "已复制 " + DesignHandoff.Code(selected) + "。";
            return status.Text;
        }

        async void Send() {
            var destination = Destination;
            var tool = destination.Tool;
            var color = selected;
            string prepared = "";
            try {
                if (tool != DesignTool.Photoshop) prepared = CopySelection();
                string path = destination.ExePath;
                if (!File.Exists(path)) {
                    status.Text = prepared + "未找到目标版本，可手动打开软件，再粘贴色块或色号。";
                    if (tool == DesignTool.Photoshop) status.Text = "所选 Photoshop 安装不可用。可点「复制色号」并在拾色器中粘贴。";
                    return;
                }
                if (tool != DesignTool.Photoshop) {
                    status.Text = prepared + DesignHandoff.Open(tool, path);
                    return;
                }
                pending = true;
                Refresh();
                string message = await DesignHandoff.SetForegroundAsync(destination, color);
                if (Destination == destination && selected == color) {
                    status.Text = message;
                    if (Window.IsVisible) status.Text += DesignHandoff.Open(tool, path);
                }
            } catch (Exception ex) {
                if (selected == color && Destination == destination)
                    status.Text = prepared + (tool == DesignTool.Photoshop ? "可点「复制色号」手动粘贴。" : "") + ex.GetBaseException().Message;
            } finally {
                if (tool == DesignTool.Photoshop) {
                    pending = false;
                    send.IsEnabled = Destination.Tool != DesignTool.Photoshop || Destination.ExePath != null;
                    if (status.Text == "正在等待 Photoshop 响应…") status.Text = "";
                }
            }
        }

        void Export() {
            var dialog = new SaveFileDialog {
                Title = "保存纯色色样", Filter = "PNG 色样 (*.png)|*.png", DefaultExt = ".png",
                FileName = selected.name + "-" + DesignHandoff.Code(selected) + ".png"
            };
            if (dialog.ShowDialog(Window) != true) return;
            try {
                using (var tile = DesignHandoff.Tile(selected))
                using (var bytes = new MemoryStream()) {
                    tile.Save(bytes, ImageFormat.Png);
                    File.WriteAllBytes(dialog.FileName, bytes.ToArray());
                }
                status.Text = "已保存色样，可导入素材库后用吸管取色。";
            } catch (Exception ex) { status.Text = "保存失败。" + ex.Message; }
        }

        internal void Close() { closing = true; Window.Close(); }
    }
}
