using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("校园网封锁开关")]
[assembly: AssemblyDescription("Windows 11 有线网卡封锁开关")]
[assembly: AssemblyProduct("校园网封锁开关")]
[assembly: AssemblyVersion("1.0.1.0")]
[assembly: AssemblyFileVersion("1.0.1.0")]
[assembly: AssemblyInformationalVersion("1.0.1")]

namespace CampusNetSwitch
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool firstInstance;
            using (Mutex mutex = new Mutex(true, @"Global\CampusNetSwitch.95527C61-169D-4A35-94A9-803963610E7D",
                out firstInstance))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (!firstInstance)
                {
                    MessageBox.Show("校园网封锁开关已经打开。", "校园网封锁开关",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                using (MainWindow window = new MainWindow())
                    Application.Run(window);
            }
        }
    }

    internal sealed class MainWindow : Form
    {
        private static readonly Color Ink = Color.FromArgb(29, 39, 54);
        private static readonly Color Muted = Color.FromArgb(77, 91, 108);
        private static readonly Color Blue = Color.FromArgb(34, 74, 183);
        private static readonly Color Green = Color.FromArgb(19, 102, 72);
        private static readonly Color Red = Color.FromArgb(153, 52, 34);
        private static readonly Color Amber = Color.FromArgb(126, 76, 14);
        private static readonly Color GreenBackground = Color.FromArgb(225, 244, 234);
        private static readonly Color RedBackground = Color.FromArgb(254, 235, 227);
        private static readonly Color AmberBackground = Color.FromArgb(255, 242, 218);
        private static readonly Color NeutralBackground = Color.FromArgb(230, 235, 245);
        private static readonly Color Divider = Color.FromArgb(222, 228, 238);

        private readonly Card banner;
        private readonly Label headline;
        private readonly Label headlineDetail;
        private readonly ComboBox adaptersBox;
        private readonly Button refreshButton;
        private readonly Label links;
        private readonly Button toggleButton;
        private readonly System.Windows.Forms.Timer timer;
        private readonly ToolTip tip;
        private readonly Font uiFont = new Font("Microsoft YaHei UI", 9.75F);
        private readonly Font titleFont = new Font("Microsoft YaHei UI", 15F, FontStyle.Bold);
        private readonly Font boldFont = new Font("Microsoft YaHei UI", 10.5F, FontStyle.Bold);

        private List<Adapter> adapters = new List<Adapter>();
        private BlockState state;
        private bool polling;
        private bool operating;

        internal MainWindow()
        {
            SuspendLayout();
            Text = "校园网封锁开关";
            Icon = Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location);
            Font = uiFont;
            ForeColor = Ink;
            BackColor = Color.FromArgb(245, 247, 251);
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(516, 338);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoValidate = AutoValidate.Disable;

            banner = new Card(NeutralBackground, Color.Empty, 14) { Bounds = new Rectangle(20, 18, 476, 91) };
            headline = Label("正在读取封锁状态…", new Rectangle(18, 8, 440, 36), titleFont, Ink);
            headlineDetail = Label("", new Rectangle(19, 44, 436, 39), uiFont, Muted);
            banner.Controls.Add(headline);
            banner.Controls.Add(headlineDetail);
            Controls.Add(banner);

            Card networkCard = new Card(Color.White, Divider, 14) { Bounds = new Rectangle(20, 121, 476, 111) };
            networkCard.Controls.Add(Label("目标有线网卡", new Rectangle(18, 9, 302, 24), boldFont, Ink));

            adaptersBox = new ComboBox {
                Bounds = new Rectangle(19, 37, 358, 30), DropDownStyle = ComboBoxStyle.DropDownList,
                AccessibleName = "目标有线网卡", Font = uiFont, TabIndex = 0,
                DropDownWidth = 425, IntegralHeight = true
            };
            adaptersBox.SelectedIndexChanged += delegate { UpdateLinks(); RenderControls(); };
            networkCard.Controls.Add(adaptersBox);

            refreshButton = MakeButton("刷新", new Rectangle(386, 34, 70, 33), Color.White, Blue, Divider);
            refreshButton.TabIndex = 1;
            refreshButton.Click += async delegate { await RefreshStateAsync(true); };
            networkCard.Controls.Add(refreshButton);
            links = Label("正在读取网络连接…", new Rectangle(19, 72, 438, 28), uiFont, Muted);
            links.AutoEllipsis = true;
            networkCard.Controls.Add(links);
            Controls.Add(networkCard);

            toggleButton = MakeButton("一键封锁", new Rectangle(20, 244, 476, 47), Blue, Color.White, Color.Empty);
            toggleButton.Font = boldFont;
            toggleButton.TabIndex = 2;
            toggleButton.Click += async delegate { await ToggleAsync(); };
            Controls.Add(toggleButton);

            Label instructions = Label("开启时先封锁 → 再开 VPN     关闭时先关 VPN → 再解封",
                new Rectangle(20, 298, 476, 26), uiFont, Muted);
            instructions.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(instructions);

            tip = new ToolTip();
            timer = new System.Windows.Forms.Timer { Interval = 2000 };
            timer.Tick += async delegate { await PollAsync(); };
            Shown += async delegate {
                await RefreshStateAsync(true);
                if (!IsDisposed)
                    timer.Start();
            };
            ResumeLayout(false);
            RenderControls();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (operating && e.CloseReason == CloseReason.UserClosing)
                e.Cancel = true;
            base.OnFormClosing(e);
        }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.F5 && refreshButton.Enabled)
            {
                refreshButton.PerformClick();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            Icon icon = disposing ? Icon : null;
            if (disposing)
            {
                if (timer != null)
                    timer.Dispose();
                if (tip != null)
                    tip.Dispose();
            }
            base.Dispose(disposing);
            if (disposing)
            {
                boldFont.Dispose();
                titleFont.Dispose();
                uiFont.Dispose();
                if (icon != null)
                    icon.Dispose();
            }
        }

        private async Task PollAsync()
        {
            if (polling || operating)
                return;
            polling = true;
            try
            {
                List<Adapter> current = await Task.Run(() => WindowsNetwork.ReadAdapters());
                if (!IsDisposed && !operating)
                {
                    adapters = current;
                    UpdateLinks();
                }
            }
            catch
            {
                if (!IsDisposed && !operating)
                {
                    links.Text = "有线 / Wi-Fi  ·  暂时无法读取连接状态";
                    links.ForeColor = Amber;
                }
            }
            finally { polling = false; }
        }

        private async Task RefreshStateAsync(bool updateSelection)
        {
            if (operating)
                return;
            operating = true;
            RenderControls();
            await ReadAndShowAsync(updateSelection);
            operating = false;
            if (!IsDisposed)
                RenderControls();
        }

        private async Task ReadAndShowAsync(bool updateSelection)
        {
            try
            {
                Tuple<List<Adapter>, BlockState> snapshot = await Task.Run(() => {
                    List<Adapter> current = WindowsNetwork.ReadAdapters();
                    using (Firewall firewall = new Firewall())
                        return Tuple.Create(current, firewall.ReadState(current));
                });

                if (IsDisposed)
                    return;

                adapters = snapshot.Item1;
                state = snapshot.Item2;
                if (updateSelection)
                    PopulateAdapters();
                UpdateLinks();
                RenderState();
            }
            catch (Exception error)
            {
                if (IsDisposed)
                    return;
                state = null;
                SetBanner("无法读取封锁状态", error.Message, Amber, AmberBackground);
            }
        }

        private async Task ToggleAsync()
        {
            if (operating || state == null)
                return;

            bool removing = state.HasRules;
            Adapter selected = adaptersBox.SelectedItem as Adapter;
            if (!removing && selected == null)
                return;

            operating = true;
            SetBanner(removing ? "正在解除封锁…" : "正在封锁校园网…", "正在更新 Windows 网络设置。", Ink,
                NeutralBackground);
            RenderControls();

            Exception failure = null;
            try
            {
                await Task.Run(() => {
                    using (Firewall firewall = new Firewall())
                    {
                        if (removing)
                            firewall.Disable();
                        else
                            firewall.Enable(selected.Id);
                    }
                });
            }
            catch (Exception error) { failure = error; }

            if (IsDisposed)
                return;

            await ReadAndShowAsync(true);
            operating = false;
            if (IsDisposed)
                return;

            RenderControls();
            if (failure != null)
                MessageBox.Show(this, failure.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void PopulateAdapters()
        {
            Adapter prior = adaptersBox.SelectedItem as Adapter;
            Guid preferred = state.HasRules ? state.AdapterId : prior != null ? prior.Id : Guid.Empty;
            adaptersBox.BeginUpdate();
            try
            {
                adaptersBox.Items.Clear();
                foreach (Adapter adapter in adapters.Where(item => !item.Wireless))
                    adaptersBox.Items.Add(adapter);

                Adapter current = WindowsNetwork.FindWired(adapters, preferred);
                if (current != null)
                    adaptersBox.SelectedItem = current;
                else if (state.HasRules && !String.IsNullOrEmpty(state.Name))
                {
                    adaptersBox.Items.Add(state.Name + "  ·  原封锁目标");
                    adaptersBox.SelectedIndex = adaptersBox.Items.Count - 1;
                }
                else if (!state.HasRules && adaptersBox.Items.Count != 0)
                {
                    Adapter campus = adapters.Find(item => !item.Wireless && item.Name == "以太网");
                    adaptersBox.SelectedIndex = campus == null ? 0 : adaptersBox.Items.IndexOf(campus);
                }
            }
            finally { adaptersBox.EndUpdate(); }
        }

        private void UpdateLinks()
        {
            Adapter selected = adaptersBox.SelectedItem as Adapter;
            Guid id = state != null && state.HasRules ? state.AdapterId : selected != null ? selected.Id : Guid.Empty;
            Adapter wired = WindowsNetwork.FindWired(adapters, id);
            Adapter wlan = adapters.Find(item => item.Wireless && item.Connected && item.Name == "WLAN") ??
                adapters.Find(item => item.Wireless && item.Connected);
            string ethernet = wired == null ? "未检测到网卡" :
                wired.Disabled ? "已在系统中禁用（请先启用）" :
                wired.Connected ? "网线已连接" : "未插网线";
            string wireless = wlan == null ? "未连接" : "已连接 (" + wlan.Name + ")";
            links.Text = "有线 [" + ethernet + "]  |  Wi-Fi [" + wireless + "]";
            links.ForeColor = (wlan == null || (wired != null && wired.Disabled)) ? Amber : Muted;
            tip.SetToolTip(links, links.Text);
            tip.SetToolTip(adaptersBox, selected == null ? "" : selected.ToString());
        }

        private void RenderState()
        {
            if (!state.HasRules)
            {
                SetBanner("● 校园网正常通行（未封锁）",
                    adapters.Exists(item => !item.Wireless) ? "有线网卡可按 Windows 当前设置通行。" :
                    "未找到物理有线网卡。接入网卡后可手动刷新。", Green, GreenBackground);
            }
            else if (state.Problem != null)
            {
                SetBanner("▲ 校园网封锁状态异常", state.Problem, Amber, AmberBackground);
            }
            else
            {
                SetBanner("■ 校园网已封锁（防漏保护生效中）",
                    state.Name + "  ·  IPv4 / IPv6 保护已配置", Red, RedBackground);
            }
        }

        private void SetBanner(string title, string detail, Color accent, Color background)
        {
            banner.Fill = background;
            banner.Invalidate();
            headline.ForeColor = accent;
            headline.Text = title;
            headlineDetail.Text = detail;
            headlineDetail.AutoEllipsis = true;
            tip.SetToolTip(headlineDetail, detail);
        }

        private void RenderControls()
        {
            bool hasRules = state != null && state.HasRules;
            adaptersBox.Enabled = !operating && state != null && !hasRules && adaptersBox.Items.Count != 0;
            refreshButton.Enabled = !operating;
            toggleButton.Enabled = !operating && state != null && (hasRules || adaptersBox.SelectedItem is Adapter);
            toggleButton.Text = hasRules ?
                (state.Problem == null ? "一键解除封锁" : "清理规则并恢复") : "一键封锁";
            toggleButton.BackColor = hasRules ? Color.FromArgb(162, 61, 42) : Blue;
            toggleButton.FlatAppearance.MouseOverBackColor = hasRules ?
                Color.FromArgb(139, 49, 34) : Color.FromArgb(27, 59, 155);
        }

        private static Label Label(string text, Rectangle bounds, Font font, Color color)
        {
            return new Label {
                Text = text, Bounds = bounds, Font = font, ForeColor = color,
                TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false
            };
        }

        private static Button MakeButton(string text, Rectangle bounds, Color fill, Color color, Color border)
        {
            Button button = new Button {
                Text = text, Bounds = bounds, FlatStyle = FlatStyle.Flat, BackColor = fill, ForeColor = color,
                UseVisualStyleBackColor = false, Cursor = Cursors.Hand
            };
            button.FlatAppearance.BorderSize = border.IsEmpty ? 0 : 1;
            if (!border.IsEmpty)
                button.FlatAppearance.BorderColor = border;
            return button;
        }

        private sealed class Card : Panel
        {
            internal Color Fill;
            private readonly Color border;
            private readonly int cornerRadius;

            internal Card(Color fill, Color border, int cornerRadius)
            {
                Fill = fill;
                this.border = border;
                this.cornerRadius = cornerRadius;
                DoubleBuffered = true;
                BackColor = Color.Transparent;
            }

            protected override void OnPaintBackground(PaintEventArgs e)
            {
                base.OnPaintBackground(e);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float diameter = 2 * cornerRadius * e.Graphics.DpiX / 96F;
                float right = Width - 1F;
                float bottom = Height - 1F;
                using (GraphicsPath path = new GraphicsPath())
                using (SolidBrush brush = new SolidBrush(Fill))
                {
                    path.AddArc(0, 0, diameter, diameter, 180, 90);
                    path.AddArc(right - diameter, 0, diameter, diameter, 270, 90);
                    path.AddArc(right - diameter, bottom - diameter, diameter, diameter, 0, 90);
                    path.AddArc(0, bottom - diameter, diameter, diameter, 90, 90);
                    path.CloseFigure();
                    e.Graphics.FillPath(brush, path);
                    if (!border.IsEmpty)
                        using (Pen outline = new Pen(border))
                            e.Graphics.DrawPath(outline, path);
                }
            }
        }
    }
}
