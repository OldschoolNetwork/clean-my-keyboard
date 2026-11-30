using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Timer = System.Windows.Forms.Timer;

[assembly: AssemblyTitle("Clean My Keyboard")]
[assembly: AssemblyProduct("Clean My Keyboard")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace CleanMyKeyboard
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool first;
            using (var single = new Mutex(true, @"Local\CleanMyKeyboard", out first))
            {
                if (!first)
                {
                    MessageBox.Show("Программа уже открыта.", "Clean My Keyboard");
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var window = new CleaningWindow()) Application.Run(window);
            }
        }
    }

    internal sealed class CleaningWindow : Form
    {
        private static readonly Color Background = Color.FromArgb(22, 24, 33);
        private static readonly Color Surface = Color.FromArgb(32, 35, 47);
        private static readonly Color TextColor = Color.FromArgb(243, 244, 252);
        private static readonly Color Muted = Color.FromArgb(184, 187, 208);
        private static readonly Color Accent = Color.FromArgb(199, 186, 255);
        private static readonly Color Amber = Color.FromArgb(250, 204, 123);
        private const int PreparationSeconds = 3;
        private readonly CheckBox keyboard, mouse;
        private readonly ComboBox duration;
        private readonly Label status;
        private readonly Button start, stop;
        private readonly ProgressRing ring;
        private readonly Timer timer = new Timer { Interval = 50 };
        private readonly int[] seconds = { 15, 30, 45, 60 };
        private readonly Stopwatch prep = new Stopwatch();
        private CleanSession session;
        private Devices selected;
        private int selectedSeconds;
        private bool closing;
        private Icon ownIcon;

        public CleaningWindow()
        {
            Text = "Clean My Keyboard";
            Font = new Font("Segoe UI", 10.5f);
            ForeColor = TextColor;
            BackColor = Background;
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(446, 416);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            ownIcon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            if (ownIcon != null) Icon = ownIcon;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(22, 14, 22, 14),
                ColumnCount = 1,
                RowCount = 8
            };
            int[] heights = { 37, 31, 111, 35, 40, 38, 50, 38 };
            foreach (int height in heights) layout.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            Controls.Add(layout);

            layout.Controls.Add(MakeLabel("Clean My Keyboard", 20, TextColor, true), 0, 0);
            layout.Controls.Add(MakeLabel("Временно отключите ввод, пока чистите устройство.", 10, Muted), 0, 1);
            ring = new ProgressRing { Dock = DockStyle.Fill, AccessibleName = "Таймер уборки", TabStop = false };
            layout.Controls.Add(ring, 0, 2);
            status = MakeLabel("Выберите, что хотите почистить.", 10.5f, TextColor);
            status.TextAlign = ContentAlignment.MiddleCenter;
            layout.Controls.Add(status, 0, 3);

            var devices = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty };
            devices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            devices.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            keyboard = MakeDevice("Клавиатура", true);
            mouse = MakeDevice("Мышь", false);
            keyboard.Margin = new Padding(0, 3, 5, 3);
            mouse.Margin = new Padding(5, 3, 0, 3);
            devices.Controls.Add(keyboard, 0, 0);
            devices.Controls.Add(mouse, 1, 0);
            layout.Controls.Add(devices, 0, 4);

            var durationRow = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty };
            durationRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            durationRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            durationRow.Controls.Add(MakeLabel("Время уборки", 10, Muted), 0, 0);
            duration = new ComboBox
            {
                Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList,
                AccessibleName = "Время уборки", Margin = new Padding(5, 4, 0, 3)
            };
            foreach (int value in seconds) duration.Items.Add(value + " сек.");
            duration.SelectedIndex = 1;
            durationRow.Controls.Add(duration, 1, 0);
            layout.Controls.Add(durationRow, 0, 5);

            var actions = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill, Margin = Padding.Empty };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            start = MakeButton("Начать уборку", Accent, Background);
            stop = MakeButton("Отменить", Surface, TextColor);
            start.Margin = new Padding(0, 7, 5, 4);
            stop.Margin = new Padding(5, 7, 0, 4);
            stop.Enabled = false;
            start.Click += delegate { Prepare(); };
            stop.Click += delegate { Cancel(); };
            actions.Controls.Add(start, 0, 0);
            actions.Controls.Add(stop, 1, 0);
            layout.Controls.Add(actions, 0, 6);
            var help = MakeLabel("Ctrl + Alt + F10  ·  разблокировать раньше", 10, Muted);
            help.TextAlign = ContentAlignment.MiddleCenter;
            layout.Controls.Add(help, 0, 7);

            keyboard.CheckedChanged += delegate { SetControls(); };
            mouse.CheckedChanged += delegate { SetControls(); };
            duration.SelectedIndexChanged += delegate { IdleRing(); };
            timer.Tick += delegate { UpdateClock(); };
            IdleRing();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (SystemInformation.HighContrast) return;
            int enabled = 1, rounded = 2, mica = 2;
            DwmSetWindowAttribute(Handle, 20, ref enabled, sizeof(int));
            DwmSetWindowAttribute(Handle, 33, ref rounded, sizeof(int));
            if (DwmSetWindowAttribute(Handle, 38, ref mica, sizeof(int)) != 0) return;
            var margins = new FrameMargins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
            if (DwmExtendFrameIntoClientArea(Handle, ref margins) == 0) BackColor = Color.Black;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct FrameMargins { public int Left, Right, Top, Bottom; }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref FrameMargins margins);

        private void Prepare()
        {
            if (prep.IsRunning || session != null || (!keyboard.Checked && !mouse.Checked)) return;
            selected = (keyboard.Checked ? Devices.Keyboard : 0) | (mouse.Checked ? Devices.Mouse : 0);
            selectedSeconds = seconds[duration.SelectedIndex];
            prep.Restart();
            TopMost = true;
            status.Text = "Отпустите клавиши и кнопки мыши.";
            SetControls();
            UpdateClock();
            timer.Start();
        }

        private void UpdateClock()
        {
            if (prep.IsRunning)
            {
                double left = PreparationSeconds - prep.Elapsed.TotalSeconds;
                if (left > 0)
                {
                    ring.ShowTime((int)Math.Ceiling(left), left / PreparationSeconds, Amber);
                    return;
                }
                prep.Reset();
                session = new CleanSession(selected, selectedSeconds);
                session.Start();
            }
            if (session == null) return;
            if (session.Finished)
            {
                string text;
                switch (session.Reason)
                {
                    case FinishReason.Busy: text = "Отпустите все кнопки и запустите снова."; break;
                    case FinishReason.Error:
                        text = "Windows не разрешила блокировку.";
                        status.AccessibleDescription = session.Error;
                        break;
                    default: text = "Готово. Управление восстановлено."; break;
                }
                Reset(text);
                if (closing) Close();
                return;
            }
            if (!session.Active) return;
            double remaining = session.SecondsLeft;
            string active = selected == Devices.Keyboard ? "Клавиатура заблокирована"
                : selected == Devices.Mouse ? "Мышь заблокирована" : "Клавиатура и мышь заблокированы";
            if (status.Text != active) status.Text = active;
            ring.ShowTime((int)Math.Ceiling(remaining), remaining / selectedSeconds, Accent);
            stop.Text = "Разблокировать";
        }

        private void SetControls()
        {
            bool cleaning = prep.IsRunning || session != null;
            start.Enabled = !cleaning && (keyboard.Checked || mouse.Checked);
            keyboard.Enabled = mouse.Enabled = duration.Enabled = !cleaning;
            stop.Enabled = cleaning;
        }

        private void Cancel()
        {
            if (session != null) session.Cancel();
            else if (prep.IsRunning) Reset("Уборка отменена.");
        }

        private void Reset(string text)
        {
            prep.Reset();
            session = null;
            timer.Stop();
            TopMost = false;
            status.Text = text;
            stop.Text = "Отменить";
            IdleRing();
            SetControls();
        }

        private void IdleRing() { ring.ShowTime(seconds[duration.SelectedIndex], 1, Accent); }

        protected override bool ProcessCmdKey(ref Message message, Keys keyData)
        {
            if (keyData == Keys.Escape && (prep.IsRunning || session != null))
            {
                Cancel();
                return true;
            }
            return base.ProcessCmdKey(ref message, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (session != null && !session.Finished && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                closing = true;
                session.Cancel();
            }
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (session != null) session.Cancel();
                timer.Dispose();
                if (ownIcon != null) ownIcon.Dispose();
            }
            base.Dispose(disposing);
        }

        private static Label MakeLabel(string text, float size, Color color, bool bold = false)
        {
            return new Label
            {
                Text = text, Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = color, TextAlign = ContentAlignment.MiddleLeft, Dock = DockStyle.Fill,
                Margin = Padding.Empty, AutoEllipsis = true
            };
        }

        private static CheckBox MakeDevice(string text, bool enabled)
        {
            return new CheckBox
            {
                Text = text, Checked = enabled, Dock = DockStyle.Fill, BackColor = Surface,
                Padding = new Padding(10, 0, 0, 0), UseVisualStyleBackColor = false, Cursor = Cursors.Hand
            };
        }

        private static Button MakeButton(string text, Color background, Color foreground)
        {
            var button = new Button
            {
                Text = text, Dock = DockStyle.Fill, FlatStyle = FlatStyle.Flat, BackColor = background,
                ForeColor = foreground, Cursor = Cursors.Hand, Font = new Font("Segoe UI", 10, FontStyle.Bold)
            };
            button.FlatAppearance.BorderSize = 0;
            return button;
        }

        private sealed class ProgressRing : Control
        {
            private int value;
            private double progress;
            private Color tint;

            public ProgressRing()
            {
                SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                Font = new Font("Segoe UI", 29, FontStyle.Bold);
            }

            public void ShowTime(int seconds, double ratio, Color tone)
            {
                value = seconds;
                progress = Math.Max(0, Math.Min(1, ratio));
                tint = tone;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var graphics = e.Graphics;
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float size = Math.Min(ClientSize.Height - 13, ClientSize.Width - 13);
                if (size <= 0) return;
                var frame = new RectangleF((Width - size) / 2, (Height - size) / 2, size, size);
                using (var track = new Pen(Surface, 6)) graphics.DrawEllipse(track, frame);
                using (var filled = new Pen(tint, 6) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    graphics.DrawArc(filled, frame, -90, (float)(360 * progress));
                TextRenderer.DrawText(graphics, value.ToString(), Font, Rectangle.Round(frame), TextColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }
}
