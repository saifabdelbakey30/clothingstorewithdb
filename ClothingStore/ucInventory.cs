using System.ComponentModel;
using System.Data;
using System.Drawing.Drawing2D;
using Microsoft.Data.SqlClient;

namespace ClothingStore
{
    /// <summary>
    /// Inventory screen. One Inventory row = one product + size + color "variant" with a quantity.
    /// Filters (search, size, color) run in SQL with parameters; stock changes use UPDATE statements.
    /// </summary>
    public partial class ucInventory : UserControl
    {
        private const int BarMax = 50;     // quantity that fills the stock bar
        private Font _boldFont;

        private readonly BindingSource _bs = new BindingSource();
        private DataTable _inventory = new DataTable();

        public ucInventory()
        {
            InitializeComponent();
            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime) return;   // do not query the DB inside the Visual Studio designer

            dgvInventory.AutoGenerateColumns = false;
            dgvInventory.AllowUserToAddRows = false;
            dgvInventory.ReadOnly = true;
            dgvInventory.MultiSelect = false;
            dgvInventory.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            dgvInventoryCol0.DataPropertyName = "ProductName";
            dgvInventoryCol1.DataPropertyName = "SizeName";
            dgvInventoryCol2.DataPropertyName = "ColorName";
            dgvInventoryCol3.DataPropertyName = "Quantity";
            dgvInventoryCol4.DataPropertyName = "Status";
            dgvInventory.DataSource = _bs;

            numQty.Minimum = 1;
            numQty.Maximum = 1000;
            txtItem.ReadOnly = true;

            LoadFilterLists();
            ReloadInventory(0);

            // ---- Event handling ----
            _bs.CurrentChanged += (s, e) => ShowSelected();
            dgvInventory.CellFormatting += DgvInventory_CellFormatting;
            btnFilter.Click += (s, e) => ReloadInventory(CurrentId);
            txtInvSearch.TextChanged += (s, e) => ReloadInventory(CurrentId);
            cmbSize.SelectedIndexChanged += (s, e) => ReloadInventory(CurrentId);
            cmbColor.SelectedIndexChanged += (s, e) => ReloadInventory(CurrentId);
            btnAddStock.Click += (s, e) => ChangeStock(+1);
            btnRemoveStock.Click += (s, e) => ChangeStock(-1);

            // ---- GDI+ : stock level bar inside the Quantity cells ----
            dgvInventory.CellPainting += DgvInventory_CellPainting;
        }

        /// <summary>Primary key (InventoryID) of the selected row, 0 when nothing is selected.</summary>
        private int CurrentId =>
            _bs.Current is DataRowView drv ? Convert.ToInt32(drv["InventoryID"]) : 0;

        private static int Qty(DataGridViewRow row) =>
            int.TryParse(Convert.ToString(row.Cells[3].Value), out int q) ? q : 0;

        private void ShowSelected()
        {
            if (_bs.Current is DataRowView drv)
                txtItem.Text = $"{drv["ProductName"]} / {drv["SizeName"]} / {drv["ColorName"]}";
            else
                txtItem.Text = "";
        }

        // ---------- loading data ----------
        private void LoadFilterLists()
        {
            try
            {
                cmbSize.Items.Clear();
                cmbSize.DisplayMember = "SizeName";
                cmbSize.ValueMember = "SizeID";
                cmbSize.DataSource = WithAllRow(Db.GetTable("SELECT SizeID, SizeName FROM Sizes ORDER BY SizeID"),
                                                "SizeID", "SizeName", "All sizes");

                cmbColor.Items.Clear();
                cmbColor.DisplayMember = "ColorName";
                cmbColor.ValueMember = "ColorID";
                cmbColor.DataSource = WithAllRow(Db.GetTable("SELECT ColorID, ColorName FROM Colors ORDER BY ColorID"),
                                                 "ColorID", "ColorName", "All colors");
            }
            catch (SqlException ex)
            {
                Db.ShowError("Loading the filter lists", ex);
            }
        }

        private static DataTable WithAllRow(DataTable t, string idCol, string nameCol, string text)
        {
            DataRow r = t.NewRow();
            r[idCol] = 0;
            r[nameCol] = text;
            t.Rows.InsertAt(r, 0);
            return t;
        }

        /// <summary>Fills the grid from the database using the current search / size / color filters.</summary>
        private void ReloadInventory(int selectId)
        {
            const string sql =
                "SELECT i.InventoryID, p.Name AS ProductName, s.SizeName, c.ColorName, i.Quantity, " +
                "       CASE WHEN i.Quantity <= 3 THEN N'Very low' WHEN i.Quantity <= 10 THEN N'Low' ELSE N'In stock' END AS Status " +
                "FROM Inventory i " +
                "INNER JOIN Products p ON p.ProductID = i.ProductID " +
                "INNER JOIN Sizes s    ON s.SizeID    = i.SizeID " +
                "INNER JOIN Colors c   ON c.ColorID   = i.ColorID " +
                "WHERE (@search = N'' OR p.Name LIKE N'%' + @search + N'%') " +
                "  AND (@size = 0 OR i.SizeID = @size) " +
                "  AND (@color = 0 OR i.ColorID = @color) " +
                "ORDER BY p.Name, s.SizeID, c.ColorID";

            int size = cmbSize.SelectedValue is int sv ? sv : 0;
            int color = cmbColor.SelectedValue is int cv ? cv : 0;

            try
            {
                var table = new DataTable();
                using (var con = new SqlConnection(Db.ConnectionString))
                using (var cmd = new SqlCommand(sql, con))
                using (var adapter = new SqlDataAdapter(cmd))
                {
                    cmd.Parameters.Add("@search", SqlDbType.NVarChar, 100).Value = txtInvSearch.Text.Trim();
                    cmd.Parameters.Add("@size", SqlDbType.Int).Value = size;
                    cmd.Parameters.Add("@color", SqlDbType.Int).Value = color;
                    adapter.Fill(table);
                }

                _inventory = table;
                _bs.DataSource = _inventory;
                if (selectId > 0)
                {
                    int idx = _bs.Find("InventoryID", selectId);
                    if (idx >= 0) _bs.Position = idx;
                }
                ShowSelected();
            }
            catch (SqlException ex)
            {
                Db.ShowError("Loading the inventory", ex);
            }
        }

        // ---------- UPDATE: add / remove stock ----------
        private void ChangeStock(int direction)
        {
            int id = CurrentId;
            if (id == 0)
            {
                MessageBox.Show("Select an item from the list first.", "Stock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            int amount = (int)numQty.Value;
            int current = Convert.ToInt32(((DataRowView)_bs.Current)["Quantity"]);
            if (direction < 0 && amount > current)
            {
                MessageBox.Show($"Only {current} in stock. You can't remove {amount}.", "Not enough stock",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            // the WHERE clause protects against stock going below zero even if someone else changed it meanwhile
            string sql = direction > 0
                ? "UPDATE Inventory SET Quantity = Quantity + @amount WHERE InventoryID = @id"
                : "UPDATE Inventory SET Quantity = Quantity - @amount WHERE InventoryID = @id AND Quantity >= @amount";

            try
            {
                using (var con = Db.OpenConnection())
                using (var cmd = new SqlCommand(sql, con))
                {
                    cmd.Parameters.Add("@amount", SqlDbType.Int).Value = amount;
                    cmd.Parameters.Add("@id", SqlDbType.Int).Value = id;
                    int rows = cmd.ExecuteNonQuery();
                    if (rows == 0)
                    {
                        MessageBox.Show("The stock could not be changed (not enough stock, or the item was deleted).",
                            "Stock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        ReloadInventory(0);
                        return;
                    }
                }
            }
            catch (SqlException ex)
            {
                Db.ShowError("Changing the stock", ex);
                return;
            }

            ReloadInventory(id);          // show the new quantity / status from the database
        }

        private void DgvInventory_CellFormatting(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 4) return;
            switch (Convert.ToString(e.Value))
            {
                case "Very low": e.CellStyle.ForeColor = Color.FromArgb(220, 38, 38); break;
                case "Low": e.CellStyle.ForeColor = Color.FromArgb(217, 119, 6); break;
                default: e.CellStyle.ForeColor = Color.FromArgb(5, 150, 105); break;
            }
            _boldFont ??= new Font(dgvInventory.Font, FontStyle.Bold);
            e.CellStyle.Font = _boldFont;
        }

        private void DgvInventory_CellPainting(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex != 3) return;

            e.Paint(e.CellBounds, DataGridViewPaintParts.Background |
                                  DataGridViewPaintParts.Border |
                                  DataGridViewPaintParts.SelectionBackground);

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int qty = Qty(dgvInventory.Rows[e.RowIndex]);
            var track = new Rectangle(e.CellBounds.X + 8, e.CellBounds.Bottom - 9, e.CellBounds.Width - 16, 4);
            int fillWidth = (int)(track.Width * Math.Min(1.0, qty / (double)BarMax));
            Color level = qty <= 3 ? Color.FromArgb(239, 68, 68)
                        : qty <= 10 ? Color.FromArgb(245, 158, 11)
                        : Color.FromArgb(16, 185, 129);

            using (var trackBrush = new SolidBrush(Color.FromArgb(229, 231, 235)))
                g.FillRectangle(trackBrush, track);
            if (fillWidth > 0)
                using (var fillBrush = new SolidBrush(level))
                    g.FillRectangle(fillBrush, new Rectangle(track.X, track.Y, fillWidth, track.Height));

            bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
            TextRenderer.DrawText(g, qty.ToString(), e.CellStyle.Font,
                new Rectangle(e.CellBounds.X + 8, e.CellBounds.Y, e.CellBounds.Width - 16, e.CellBounds.Height - 8),
                selected ? e.CellStyle.SelectionForeColor : e.CellStyle.ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            e.Handled = true;
        }
    }
}
