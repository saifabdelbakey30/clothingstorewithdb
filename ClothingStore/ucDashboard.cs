using System.ComponentModel;
using System.Data;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Microsoft.Data.SqlClient;

namespace ClothingStore
{
    public partial class ucDashboard : UserControl
    {
        private readonly Panel _pnlDonut = new Panel();
        private Panel[] _cards;

        private static readonly Color[] Accents =
        {
            Color.FromArgb(37, 99, 235),   // blue
            Color.FromArgb(16, 185, 129),  // green
            Color.FromArgb(245, 158, 11),  // amber
            Color.FromArgb(239, 68, 68)    // red
        };

        // Tiny trend lines drawn inside each KPI card (last 7 days, loaded from the database).
        private float[][] _sparks =
        {
            new float[7], new float[7], new float[7], new float[7]
        };

        // Stock distribution used by the donut chart (loaded from the database).
        private static readonly Color[] DonutColors =
        {
            Color.FromArgb(37, 99, 235), Color.FromArgb(236, 72, 153),
            Color.FromArgb(245, 158, 11), Color.FromArgb(16, 185, 129),
            Color.FromArgb(139, 92, 246), Color.FromArgb(20, 184, 166)
        };
        private readonly List<(string Name, int Value, Color Color)> _stockByCategory =
            new List<(string, int, Color)>();

        public ucDashboard()
        {
            InitializeComponent();
            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime) return;   // do not query the DB inside the Visual Studio designer
            dgvRecent.AutoGenerateColumns = false;
            dgvRecent.AllowUserToAddRows = false;
            dgvRecent.ReadOnly = true;
            dgvRecentCol0.DataPropertyName = "OrderNo";
            dgvRecentCol1.DataPropertyName = "Customer";
            dgvRecentCol2.DataPropertyName = "TotalAmount";
            dgvRecentCol2.DefaultCellStyle.Format = "C2";
            dgvRecentCol2.DefaultCellStyle.FormatProvider = UiHelper.US;
            dgvRecentCol3.DataPropertyName = "SaleDate";
            dgvRecentCol3.DefaultCellStyle.Format = "MMM dd";
            dgvRecentCol3.DefaultCellStyle.FormatProvider = UiHelper.US;

            dgvLow.AutoGenerateColumns = false;
            dgvLow.AllowUserToAddRows = false;
            dgvLow.ReadOnly = true;
            dgvLowCol0.DataPropertyName = "Item";
            dgvLowCol1.DataPropertyName = "Quantity";

            SetupCards();
            SetupDonut();
            LoadDashboard();

            // Event handling: clicking a recent sale shows its details.
            dgvRecent.CellDoubleClick += (s, e) =>
            {
                if (e.RowIndex < 0) return;
                var r = dgvRecent.Rows[e.RowIndex];
                MessageBox.Show($"Order {r.Cells[0].Value}\nCustomer: {r.Cells[1].Value}\nTotal: {r.Cells[2].FormattedValue}\nDate: {r.Cells[3].FormattedValue}",
                    "Order details", MessageBoxButtons.OK, MessageBoxIcon.Information);
            };
        }

        // ---------- load everything from the database ----------
        private void LoadDashboard()
        {
            try
            {
                using (var con = Db.OpenConnection())
                {
                    // --- KPI numbers: ExecuteScalar returns ONE value each ---
                    decimal salesToday = ScalarDecimal(con,
                        "SELECT ISNULL(SUM(TotalAmount), 0) FROM Sales WHERE CAST(SaleDate AS DATE) = CAST(GETDATE() AS DATE)");
                    int ordersToday = ScalarInt(con,
                        "SELECT COUNT(*) FROM Sales WHERE CAST(SaleDate AS DATE) = CAST(GETDATE() AS DATE)");
                    int products = ScalarInt(con, "SELECT COUNT(*) FROM Products");
                    int lowStock = ScalarInt(con, "SELECT COUNT(*) FROM Inventory WHERE Quantity <= 10");

                    lblCardValue1.Text = UiHelper.Money(salesToday);
                    lblCardValue2.Text = ordersToday.ToString();
                    lblCardValue3.Text = products.ToString();
                    lblCardValue4.Text = lowStock.ToString();

                    // --- sparklines: last 7 days per day ---
                    _sparks = new[]
                    {
                        Last7Days(con, "SELECT CAST(SaleDate AS DATE) AS D, SUM(TotalAmount) AS V FROM Sales GROUP BY CAST(SaleDate AS DATE)"),
                        Last7Days(con, "SELECT CAST(SaleDate AS DATE) AS D, COUNT(*) AS V FROM Sales GROUP BY CAST(SaleDate AS DATE)"),
                        Last7Days(con, "SELECT CAST(p.CreatedAt AS DATE) AS D, COUNT(*) AS V FROM Products p GROUP BY CAST(p.CreatedAt AS DATE)"),
                        Last7Days(con, "SELECT CAST(s.SaleDate AS DATE) AS D, SUM(si.Quantity) AS V FROM Sales s " +
                                       "INNER JOIN SaleItems si ON si.SaleID = s.SaleID GROUP BY CAST(s.SaleDate AS DATE)")
                    };

                    // --- stock by category (for the donut) ---
                    _stockByCategory.Clear();
                    using (var cmd = new SqlCommand(
                        "SELECT c.Name, ISNULL(SUM(i.Quantity), 0) AS Total " +
                        "FROM Categories c " +
                        "LEFT JOIN Products p ON p.CategoryID = c.CategoryID " +
                        "LEFT JOIN Inventory i ON i.ProductID = p.ProductID " +
                        "GROUP BY c.Name ORDER BY Total DESC", con))
                    using (SqlDataReader r = cmd.ExecuteReader())
                    {
                        int n = 0;
                        while (r.Read())
                        {
                            _stockByCategory.Add((r.GetString(0), Convert.ToInt32(r[1]), DonutColors[n % DonutColors.Length]));
                            n++;
                        }
                    }
                }

                // --- recent sales + low stock (disconnected: DataTable -> grid) ---
                dgvRecent.DataSource = Db.GetTable(
                    "SELECT TOP (8) N'#' + CAST(SaleID AS NVARCHAR(10)) AS OrderNo, " +
                    "       ISNULL(CustomerName, N'Walk-in') AS Customer, TotalAmount, SaleDate " +
                    "FROM Sales ORDER BY SaleDate DESC, SaleID DESC");

                dgvLow.DataSource = Db.GetTable(
                    "SELECT TOP (10) p.Name + N' ' + s.SizeName + N' ' + c.ColorName AS Item, i.Quantity " +
                    "FROM Inventory i " +
                    "INNER JOIN Products p ON p.ProductID = i.ProductID " +
                    "INNER JOIN Sizes s ON s.SizeID = i.SizeID " +
                    "INNER JOIN Colors c ON c.ColorID = i.ColorID " +
                    "WHERE i.Quantity <= 10 ORDER BY i.Quantity, p.Name");

                foreach (var card in _cards) card.Invalidate();
                _pnlDonut.Invalidate();
            }
            catch (SqlException ex)
            {
                Db.ShowError("Loading the dashboard", ex);
            }
        }

        private static int ScalarInt(SqlConnection con, string sql)
        {
            using (var cmd = new SqlCommand(sql, con))
            {
                object o = cmd.ExecuteScalar();
                return o == null || o == DBNull.Value ? 0 : Convert.ToInt32(o);
            }
        }

        private static decimal ScalarDecimal(SqlConnection con, string sql)
        {
            using (var cmd = new SqlCommand(sql, con))
            {
                object o = cmd.ExecuteScalar();
                return o == null || o == DBNull.Value ? 0m : Convert.ToDecimal(o);
            }
        }

        /// <summary>Runs a "date, value" query and returns 7 values (today and the 6 days before; 0 when no data).</summary>
        private static float[] Last7Days(SqlConnection con, string groupedSql)
        {
            var result = new float[7];
            string sql = "SELECT D, V FROM (" + groupedSql + ") x WHERE D >= @from";
            using (var cmd = new SqlCommand(sql, con))
            {
                cmd.Parameters.Add("@from", SqlDbType.Date).Value = DateTime.Today.AddDays(-6);
                using (SqlDataReader r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        int idx = (int)(r.GetDateTime(0).Date - DateTime.Today.AddDays(-6)).TotalDays;
                        if (idx >= 0 && idx < 7 && !r.IsDBNull(1)) result[idx] = Convert.ToSingle(r[1]);
                    }
                }
            }
            return result;
        }

        // ---------- KPI cards (GDI+) ----------
        private void SetupCards()
        {
            _cards = new[] { pnlCard1, pnlCard2, pnlCard3, pnlCard4 };
            foreach (var card in _cards)
            {
                UiHelper.EnableDoubleBuffer(card);
                card.Paint += Card_Paint;
                foreach (Control c in card.Controls)
                    if (c is Label l) l.BackColor = Color.Transparent;   // let the GDI+ drawing show through
            }
        }

        private void Card_Paint(object sender, PaintEventArgs e)
        {
            var card = (Panel)sender;
            int idx = Array.IndexOf(_cards, card);
            if (idx < 0) return;

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // accent strip on the left
            using (var brush = new SolidBrush(Accents[idx]))
                g.FillRectangle(brush, 0, 0, 5, card.Height);

            // sparkline in the bottom-right corner
            float[] data = _sparks[idx];
            var area = new RectangleF(card.Width - 92, card.Height - 36, 80, 24);
            float max = data.Max(), min = data.Min();
            float range = Math.Max(1f, max - min);
            var pts = new PointF[data.Length];
            for (int i = 0; i < data.Length; i++)
            {
                float x = area.Left + i * area.Width / (data.Length - 1);
                float y = area.Bottom - (data[i] - min) / range * area.Height;
                pts[i] = new PointF(x, y);
            }
            using (var pen = new Pen(Accents[idx], 2f) { LineJoin = LineJoin.Round })
                g.DrawLines(pen, pts);
            using (var brush = new SolidBrush(Accents[idx]))
                g.FillEllipse(brush, pts[pts.Length - 1].X - 3, pts[pts.Length - 1].Y - 3, 6, 6);
        }

        // ---------- Donut chart (GDI+) ----------
        private void SetupDonut()
        {
            dgvLow.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            dgvLow.Height = 170;

            _pnlDonut.Location = new Point(dgvLow.Left, dgvLow.Bottom + 12);
            _pnlDonut.Size = new Size(dgvLow.Width, 210);
            _pnlDonut.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _pnlDonut.BackColor = Color.FromArgb(243, 246, 250);
            UiHelper.EnableDoubleBuffer(_pnlDonut);
            _pnlDonut.Paint += Donut_Paint;
            Controls.Add(_pnlDonut);
        }

        private void Donut_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            using (var titleFont = new Font("Segoe UI", 10f, FontStyle.Bold))
            using (var textFont = new Font("Segoe UI", 9f))
            using (var bigFont = new Font("Segoe UI", 14f, FontStyle.Bold))
            using (var dark = new SolidBrush(Color.FromArgb(30, 64, 175)))
            using (var grey = new SolidBrush(Color.FromArgb(75, 85, 99)))
            {
                g.DrawString("Stock by category", titleFont, dark, 12, 8);

                const int thickness = 26;
                var ring = new Rectangle(28, 48, 104, 104);   // arc is centred on the pen line
                int total = _stockByCategory.Sum(s => s.Value);
                if (total <= 0)
                {
                    g.DrawString("No stock data", textFont, grey, 28, 90);
                    return;
                }
                float start = -90f;

                foreach (var slice in _stockByCategory)
                {
                    float sweep = slice.Value * 360f / total;
                    using (var pen = new Pen(slice.Color, thickness))
                        g.DrawArc(pen, ring, start, Math.Max(1f, sweep - 1.5f));
                    start += sweep;
                }

                var centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString(total + " pcs", bigFont, dark, new RectangleF(ring.X, ring.Y, ring.Width, ring.Height), centre);

                // legend
                int y = 52;
                foreach (var slice in _stockByCategory)
                {
                    using (var b = new SolidBrush(slice.Color))
                        g.FillRectangle(b, 160, y + 3, 12, 12);
                    g.DrawString($"{slice.Name}  {slice.Value * 100 / total}%", textFont, grey, 178, y);
                    y += 26;
                }
            }
        }
    }
}
