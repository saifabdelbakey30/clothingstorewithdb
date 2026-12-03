using System.ComponentModel;
using System.Data;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Text;
using Microsoft.Data.SqlClient;

namespace ClothingStore
{
    /// <summary>
    /// Reports screen. Every report is a GROUP BY query on the real tables; the result is loaded into a
    /// DataTable (SqlDataAdapter.Fill), shown in the DataGridView, drawn as a GDI+ chart and exportable to CSV.
    /// </summary>
    public partial class ucReports : UserControl
    {
        private readonly List<(string Label, double Value)> _chartData = new List<(string, double)>();
        private readonly BindingSource _bs = new BindingSource();
        private string _chartTitle = "";

        public ucReports()
        {
            InitializeComponent();
            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime) return;   // do not query the DB inside the Visual Studio designer

            if (cmbReport.SelectedIndex < 0) cmbReport.SelectedIndex = 0;

            // default range: the last 7 days (today included)
            dtpFrom.Value = DateTime.Today.AddDays(-6);
            dtpTo.Value = DateTime.Today;

            dgvReport.AutoGenerateColumns = false;
            dgvReport.AllowUserToAddRows = false;
            dgvReport.ReadOnly = true;
            dgvReportCol0.DataPropertyName = "C0";
            dgvReportCol1.DataPropertyName = "C1";
            dgvReportCol2.DataPropertyName = "C2";
            dgvReportCol3.DataPropertyName = "C3";
            dgvReportCol3.DefaultCellStyle.Format = "C2";
            dgvReportCol3.DefaultCellStyle.FormatProvider = UiHelper.US;
            dgvReportCol0.DefaultCellStyle.FormatProvider = UiHelper.US;
            dgvReport.DataSource = _bs;

            // GDI+ chart surface
            lblChartHint.Visible = false;
            UiHelper.EnableDoubleBuffer(pnlChart);
            pnlChart.Paint += PnlChart_Paint;
            pnlChart.Resize += (s, e) => pnlChart.Invalidate();

            // Event handling
            btnGenerate.Click += (s, e) => GenerateReport();
            cmbReport.SelectedIndexChanged += (s, e) => GenerateReport();
            btnExport.Click += BtnExport_Click;

            GenerateReport();
        }

        // ---------------- data ----------------
        private void GenerateReport()
        {
            bool inventory = cmbReport.SelectedIndex == 1;
            dtpFrom.Enabled = dtpTo.Enabled = !inventory;      // the inventory report has no date range

            if (!inventory && dtpFrom.Value.Date > dtpTo.Value.Date)
            {
                MessageBox.Show("The 'From' date must be before the 'To' date.", "Invalid range",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string sql;
            switch (cmbReport.SelectedIndex)
            {
                case 0:     // sales per day
                    SetHeaders("Date", "Orders", "Items sold", "Revenue", "MMM dd");
                    sql = "SELECT CAST(s.SaleDate AS DATE) AS C0, COUNT(DISTINCT s.SaleID) AS C1, " +
                          "       SUM(si.Quantity) AS C2, SUM(si.Quantity * si.UnitPrice) AS C3 " +
                          "FROM Sales s INNER JOIN SaleItems si ON si.SaleID = s.SaleID " +
                          "WHERE s.SaleDate >= @from AND s.SaleDate < @to " +
                          "GROUP BY CAST(s.SaleDate AS DATE) ORDER BY C0";
                    _chartTitle = $"Daily revenue ({dtpFrom.Value.ToString("MMM dd", UiHelper.US)} - {dtpTo.Value.ToString("MMM dd", UiHelper.US)})";
                    break;
                case 1:     // inventory per category
                    SetHeaders("Category", "Products", "Items in stock", "Stock value", "");
                    sql = "SELECT c.Name AS C0, COUNT(DISTINCT p.ProductID) AS C1, " +
                          "       ISNULL(SUM(i.Quantity), 0) AS C2, ISNULL(SUM(i.Quantity * p.Price), 0) AS C3 " +
                          "FROM Categories c " +
                          "LEFT JOIN Products p ON p.CategoryID = c.CategoryID " +
                          "LEFT JOIN Inventory i ON i.ProductID = p.ProductID " +
                          "GROUP BY c.Name ORDER BY C3 DESC";
                    _chartTitle = "Inventory value by category";
                    break;
                default:    // top products
                    SetHeaders("Product", "Orders", "Items sold", "Revenue", "");
                    sql = "SELECT TOP (10) p.Name AS C0, COUNT(DISTINCT si.SaleID) AS C1, " +
                          "       SUM(si.Quantity) AS C2, SUM(si.Quantity * si.UnitPrice) AS C3 " +
                          "FROM SaleItems si " +
                          "INNER JOIN Sales s ON s.SaleID = si.SaleID " +
                          "INNER JOIN Inventory i ON i.InventoryID = si.InventoryID " +
                          "INNER JOIN Products p ON p.ProductID = i.ProductID " +
                          "WHERE s.SaleDate >= @from AND s.SaleDate < @to " +
                          "GROUP BY p.Name ORDER BY C3 DESC";
                    _chartTitle = "Top products by revenue";
                    break;
            }

            DataTable table = new DataTable();
            try
            {
                using (var con = new SqlConnection(Db.ConnectionString))
                using (var cmd = new SqlCommand(sql, con))
                using (var adapter = new SqlDataAdapter(cmd))
                {
                    if (!inventory)
                    {
                        cmd.Parameters.Add("@from", SqlDbType.DateTime).Value = dtpFrom.Value.Date;
                        cmd.Parameters.Add("@to", SqlDbType.DateTime).Value = dtpTo.Value.Date.AddDays(1);   // include the whole last day
                    }
                    adapter.Fill(table);
                }
            }
            catch (SqlException ex)
            {
                Db.ShowError("Generating the report", ex);
                return;
            }

            _bs.DataSource = table;

            // chart data + summary numbers come from the rows we just loaded
            _chartData.Clear();
            decimal totalValue = 0;
            long totalItems = 0;
            foreach (DataRow row in table.Rows)
            {
                string label = row["C0"] is DateTime dt ? dt.ToString("MMM dd", UiHelper.US) : Convert.ToString(row["C0"]);
                decimal value = row["C3"] == DBNull.Value ? 0m : Convert.ToDecimal(row["C3"]);
                _chartData.Add((label, (double)value));
                totalValue += value;
                totalItems += row["C2"] == DBNull.Value ? 0 : Convert.ToInt64(row["C2"]);
            }

            string what = cmbReport.SelectedIndex == 1 ? "stock value" : "revenue";
            string avg = table.Rows.Count > 0 ? "  |  average " + UiHelper.Money(Math.Round(totalValue / table.Rows.Count, 2)) : "";
            _chartTitle += $"  |  {table.Rows.Count} rows, {totalItems} items, total {what} {UiHelper.Money(totalValue)}{avg}";   // totals calculated from the report rows

            pnlChart.Invalidate();
        }

        private void SetHeaders(string a, string b, string c, string d, string firstColumnFormat)
        {
            dgvReportCol0.HeaderText = a;
            dgvReportCol1.HeaderText = b;
            dgvReportCol2.HeaderText = c;
            dgvReportCol3.HeaderText = d;
            dgvReportCol0.DefaultCellStyle.Format = firstColumnFormat;
        }

        // ---------------- export ----------------
        private void BtnExport_Click(object sender, EventArgs e)
        {
            if (dgvReport.Rows.Count == 0)
            {
                MessageBox.Show("There is nothing to export.", "Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (var dlg = new SaveFileDialog { Filter = "CSV file (*.csv)|*.csv", FileName = "report.csv" })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                try
                {
                    var sb = new StringBuilder();
                    sb.AppendLine(string.Join(",", dgvReport.Columns.Cast<DataGridViewColumn>().Select(c => Quote(c.HeaderText))));
                    foreach (DataGridViewRow row in dgvReport.Rows)
                        sb.AppendLine(string.Join(",", row.Cells.Cast<DataGridViewCell>().Select(c => Quote(Convert.ToString(c.FormattedValue)))));
                    File.WriteAllText(dlg.FileName, sb.ToString(), Encoding.UTF8);
                    MessageBox.Show("Report exported successfully.", "Export", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    MessageBox.Show("The file could not be saved: " + ex.Message, "Export", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private static string Quote(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";

        // ---------------- GDI+ chart ----------------
        private static double NiceMax(double v)
        {
            if (v <= 0) return 1;
            double exp = Math.Pow(10, Math.Floor(Math.Log10(v)));
            double f = v / exp;
            double nf = f <= 1 ? 1 : f <= 2 ? 2 : f <= 5 ? 5 : 10;
            return nf * exp;
        }

        private void PnlChart_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Rectangle r = pnlChart.ClientRectangle;
            if (r.Width < 100 || r.Height < 100) return;

            using (var bg = new LinearGradientBrush(r, Color.White, Color.FromArgb(243, 246, 250), 90f))
                g.FillRectangle(bg, r);

            using (var titleFont = new Font("Segoe UI", 11f, FontStyle.Bold))
            using (var textFont = new Font("Segoe UI", 8.5f))
            using (var titleBrush = new SolidBrush(Color.FromArgb(30, 64, 175)))
            using (var textBrush = new SolidBrush(Color.FromArgb(75, 85, 99)))
            using (var gridPen = new Pen(Color.FromArgb(229, 231, 235)))
            using (var axisPen = new Pen(Color.FromArgb(156, 163, 175), 1.5f))
            {
                g.DrawString(_chartTitle, titleFont, titleBrush, 15, 8);

                if (_chartData.Count == 0)
                {
                    var mid = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                    g.DrawString("No data for the selected range", textFont, textBrush, r, mid);
                    return;
                }

                var plot = new Rectangle(75, 42, r.Width - 75 - 30, r.Height - 42 - 38);
                double max = NiceMax(_chartData.Max(d => d.Value));
                var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center };
                var centre = new StringFormat { Alignment = StringAlignment.Center };

                // horizontal grid + y labels
                for (int i = 0; i <= 4; i++)
                {
                    float gy = plot.Bottom - i * plot.Height / 4f;
                    g.DrawLine(gridPen, plot.Left, gy, plot.Right, gy);
                    string label = UiHelper.Money((decimal)(max * i / 4));
                    g.DrawString(label, textFont, textBrush, new RectangleF(0, gy - 10, plot.Left - 8, 20), right);
                }

                // bars
                int n = _chartData.Count;
                float slot = plot.Width / (float)n;
                float barW = Math.Min(70f, slot * 0.55f);
                var linePts = new List<PointF>();

                for (int i = 0; i < n; i++)
                {
                    float h = Math.Max(2f, (float)(_chartData[i].Value / max * plot.Height));
                    float x = plot.Left + i * slot + (slot - barW) / 2f;
                    var bar = new RectangleF(x, plot.Bottom - h, barW, h);

                    using (var brush = new LinearGradientBrush(bar, Color.FromArgb(96, 165, 250), Color.FromArgb(37, 99, 235), 90f))
                        g.FillRectangle(brush, bar);

                    g.DrawString(UiHelper.Money((decimal)_chartData[i].Value), textFont, textBrush,
                        new RectangleF(x - 15, bar.Top - 18, barW + 30, 16), centre);
                    g.DrawString(_chartData[i].Label, textFont, textBrush,
                        new RectangleF(plot.Left + i * slot, plot.Bottom + 6, slot, 18), centre);

                    linePts.Add(new PointF(x + barW / 2f, bar.Top));
                }

                // trend line over the bars
                if (linePts.Count > 1)
                    using (var linePen = new Pen(Color.FromArgb(245, 158, 11), 2.5f) { LineJoin = LineJoin.Round })
                        g.DrawLines(linePen, linePts.ToArray());
                foreach (var p in linePts)
                {
                    g.FillEllipse(Brushes.White, p.X - 5, p.Y - 5, 10, 10);
                    using (var pen = new Pen(Color.FromArgb(245, 158, 11), 2f))
                        g.DrawEllipse(pen, p.X - 5, p.Y - 5, 10, 10);
                }

                // axes
                g.DrawLine(axisPen, plot.Left, plot.Top, plot.Left, plot.Bottom);
                g.DrawLine(axisPen, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
            }
        }
    }
}
