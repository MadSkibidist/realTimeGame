using System.Drawing.Drawing2D;

namespace LagCompensationClient;

internal sealed class GameForm : Form
{
    private readonly NetworkClient network;
    private readonly System.Windows.Forms.Timer renderTimer;
    private readonly HashSet<Keys> heldKeys = new();
    private WorldSnapshot? state;

    public GameForm()
    {
        Text = "Real-time Lag Compensation — WinForms";
        ClientSize = new Size(1100, 720);
        MinimumSize = new Size(800, 560);
        BackColor = Color.FromArgb(9, 12, 20);
        DoubleBuffered = true;
        KeyPreview = true;

        network = new NetworkClient();
        KeyDown += HandleKeyDown;
        KeyUp += (_, e) => heldKeys.Remove(e.KeyCode);
        FormClosing += (_, _) => network.Dispose();

        renderTimer = new System.Windows.Forms.Timer { Interval = 16 };
        renderTimer.Tick += (_, _) =>
        {
            state = network.GetLatestSnapshot();
            Invalidate();
        };
        renderTimer.Start();
    }

    private void HandleKeyDown(object? sender, KeyEventArgs e)
    {
        if (!heldKeys.Add(e.KeyCode)) return;
        if (e.KeyCode == Keys.F) network.FirePlayer1();
        else if (e.KeyCode == Keys.J) network.FirePlayer2();
        else if (e.KeyCode == Keys.Space)
        {
            network.FirePlayer1();
            network.FirePlayer2();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        RectangleF arena = new(55, 75, ClientSize.Width - 110, ClientSize.Height - 150);

        using (var bg = new SolidBrush(Color.FromArgb(17, 24, 38)))
            g.FillRoundedRectangle(bg, arena, 18);
        using (var pen = new Pen(Color.FromArgb(55, 73, 96), 2))
            g.DrawRoundedRectangle(pen, arena, 18);

        PointF p1 = ToScreen(-7, -4, arena);
        PointF p2 = ToScreen(7, 4, arena);
        PointF apex = ToScreen(0, 0, arena);

        using (var line1 = new Pen(Color.FromArgb(45, 135, 175), 2) { DashPattern = new[] { 5f, 6f } })
        using (var line2 = new Pen(Color.FromArgb(175, 112, 42), 2) { DashPattern = new[] { 5f, 6f } })
        {
            g.DrawLine(line1, p1, apex);
            g.DrawLine(line2, p2, apex);
        }

        DrawTurret(g, p1, Color.DeepSkyBlue, 45, "PLAYER 1  [F]");
        DrawTurret(g, p2, Color.Orange, 225, "PLAYER 2  [J]");

        if (state is not null)
        {
            if (state.bullets is not null)
            {
                foreach (BulletSnapshot bullet in state.bullets)
                {
                    PointF point = ToScreen(bullet.x, bullet.y, arena);
                    using var brush = new SolidBrush(bullet.owner == 1 ? Color.DeepSkyBlue : Color.Orange);
                    g.FillEllipse(brush, point.X - 7, point.Y - 7, 14, 14);
                    using var glow = new Pen(Color.FromArgb(100, brush.Color), 3);
                    g.DrawEllipse(glow, point.X - 10, point.Y - 10, 20, 20);
                }
            }

            if (state.isColliding)
            {
                PointF hit = ToScreen(state.hitX, state.hitY, arena);
                using var pen = new Pen(Color.Red, 4);
                g.DrawEllipse(pen, hit.X - 16, hit.Y - 16, 32, 32);
                g.DrawLine(pen, hit.X - 23, hit.Y, hit.X + 23, hit.Y);
                g.DrawLine(pen, hit.X, hit.Y - 23, hit.X, hit.Y + 23);
            }
        }

        DrawHud(g);
    }

    private void DrawHud(Graphics g)
    {
        using var titleFont = new Font("Segoe UI", 17, FontStyle.Bold);
        using var normalFont = new Font("Segoe UI", 10, FontStyle.Regular);
        using var boldFont = new Font("Segoe UI", 12, FontStyle.Bold);
        using var white = new SolidBrush(Color.White);
        using var muted = new SolidBrush(Color.FromArgb(165, 180, 200));
        g.DrawString("REAL-TIME SHOOTING TEST", titleFont, white, 28, 17);
        g.DrawString("F: Player 1     J: Player 2     SPACE: both players", normalFont, muted, 30, 47);

        string mode = state is null ? "WAITING FOR SERVER" :
            state.withCalculations ? "WITH CALCULATIONS" : "WITHOUT CALCULATIONS";
        Color modeColor = state is null ? Color.Gold :
            state.withCalculations ? Color.DeepSkyBlue : Color.Yellow;
        using var modeBrush = new SolidBrush(modeColor);
        g.DrawString(mode, boldFont, modeBrush, 30, ClientSize.Height - 57);

        string status = state?.message;
        if (string.IsNullOrWhiteSpace(status)) status = "READY — waiting for shots";
        using var statusBrush = new SolidBrush(status == "FORBIDDEN" ? Color.Red : Color.White);
        SizeF statusSize = g.MeasureString(status, boldFont);
        g.DrawString(status, boldFont, statusBrush, ClientSize.Width - statusSize.Width - 30, ClientSize.Height - 57);

        g.DrawString("Server: 127.0.0.1:9050   |   Clumsy: delay UDP source port 9052 by 150 ms",
            normalFont, muted, 30, ClientSize.Height - 29);
    }

    private static PointF ToScreen(float x, float y, RectangleF arena)
    {
        return new PointF(
            arena.Left + (x + 9f) / 18f * arena.Width,
            arena.Bottom - (y + 6f) / 12f * arena.Height);
    }

    private static void DrawTurret(Graphics g, PointF center, Color color, float angle, string label)
    {
        using var body = new SolidBrush(color);
        using var outline = new Pen(Color.White, 2);
        g.FillEllipse(body, center.X - 19, center.Y - 19, 38, 38);
        g.DrawEllipse(outline, center.X - 19, center.Y - 19, 38, 38);

        double radians = angle * Math.PI / 180.0;
        PointF end = new(
            center.X + (float)Math.Cos(radians) * 46,
            center.Y - (float)Math.Sin(radians) * 46);
        using var barrel = new Pen(Color.White, 9) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(barrel, center, end);

        using var font = new Font("Segoe UI", 10, FontStyle.Bold);
        using var text = new SolidBrush(color);
        SizeF size = g.MeasureString(label, font);
        float y = center.Y < g.VisibleClipBounds.Height / 2 ? center.Y + 29 : center.Y - 52;
        g.DrawString(label, font, text, center.X - size.Width / 2, y);
    }
}

internal static class GraphicsExtensions
{
    public static void FillRoundedRectangle(this Graphics graphics, Brush brush, RectangleF rect, float radius)
    {
        using var path = RoundedPath(rect, radius);
        graphics.FillPath(brush, path);
    }

    public static void DrawRoundedRectangle(this Graphics graphics, Pen pen, RectangleF rect, float radius)
    {
        using var path = RoundedPath(rect, radius);
        graphics.DrawPath(pen, path);
    }

    private static GraphicsPath RoundedPath(RectangleF rect, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
