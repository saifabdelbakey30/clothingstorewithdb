using System.ComponentModel;
using System.Data;
using Microsoft.Data.SqlClient;

namespace ClothingStore
{
    /// <summary>
    /// Sales screen. Product tiles come from the database; the order is kept in a DataTable bound to the
    /// cart grid. Checkout saves the sale inside ONE database transaction (Sales + SaleItems + stock update).
    /// </summary>
    public partial class ucSales : UserControl
    {
        private readonly List<(Panel Panel, Label Name, Label Price, Button Add)> _tiles =
            new List<(Panel, Label, Label, Button)>();
        private readonly (int Id, string Name, decimal Price)[] _tileProducts = new (int, string, decimal)[6];

        // the order being built (disconnected data) + the BindingSource used by the grid
        private readonly DataTable _cart = new DataTable();
        private readonly BindingSource _cartBs = new BindingSource();

        public ucSales()
        {
            InitializeComponent();
            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime) return;   // do not query the DB inside the Visual Studio designer

            _tiles.Add((pnlProduct1, lblProductName1, lblProductPrice1, btnAddToOrder1));
            _tiles.Add((pnlProduct2, lblProductName2, lblProductPrice2, btnAddToOrder2));
            _tiles.Add((pnlProduct3, lblProductName3, lblProductPrice3, btnAddToOrder3));
            _tiles.Add((pnlProduct4, lblProductName4, lblProductPrice4, btnAddToOrder4));
            _tiles.Add((pnlProduct5, lblProductName5, lblProductPrice5, btnAddToOrder5));
            _tiles.Add((pnlProduct6, lblProductName6, lblProductPrice6, btnAddToOrder6));

            // ---- cart: DataTable -> BindingSource -> DataGridView ----
            _cart.Columns.Add("InventoryID", typeof(int));
            _cart.Columns.Add("Item", typeof(string));
            _cart.Columns.Add("Qty", typeof(int));
            _cart.Columns.Add("UnitPrice", typeof(decimal));
            _cart.Columns.Add("LineTotal", typeof(decimal));
            _cartBs.DataSource = _cart;

            dgvCart.AutoGenerateColumns = false;
            dgvCart.AllowUserToAddRows = false;
            dgvCart.ReadOnly = true;
            dgvCart.MultiSelect = false;
            dgvCart.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            dgvCartCol0.DataPropertyName = "Item";
            dgvCartCol1.DataPropertyName = "Qty";
            dgvCartCol2.DataPropertyName = "LineTotal";
            dgvCartCol2.DefaultCellStyle.Format = "C2";
            dgvCartCol2.DefaultCellStyle.FormatProvider = UiHelper.US;
            dgvCart.DataSource = _cartBs;

            if (cmbPayment.SelectedIndex < 0 && cmbPayment.Items.Count > 0) cmbPayment.SelectedIndex = 0;

            // ---- Event handling ----
            for (int i = 0; i < _tiles.Count; i++)
            {
                int index = i;
                _tiles[i].Add.Click += (s, e) =>
                {
                    var p = _tileProducts[index];
                    AddToCart(p.Id, p.Name, p.Price);
                };
            }
            txtProductSearch.TextChanged += (s, e) => LoadTiles();
            btnRemoveItem.Click += BtnRemoveItem_Click;
            btnCheckout.Click += BtnCheckout_Click;

            LoadTiles();
            UpdateTotal();
        }

        // ---------- products shown as tiles (search runs in SQL) ----------
        private void LoadTiles()
        {
            var found = new List<(int Id, string Name, decimal Price)>();
            try
            {
                using (var con = Db.OpenConnection())
                using (var cmd = new SqlCommand(
                    "SELECT TOP (6) ProductID, Name, Price FROM Products " +
                    "WHERE (@search = N'' OR Name LIKE N'%' + @search + N'%') ORDER BY Name", con))
                {
                    cmd.Parameters.Add("@search", SqlDbType.NVarChar, 100).Value = txtProductSearch.Text.Trim();
                    using (SqlDataReader r = cmd.ExecuteReader())
                        while (r.Read())
                            found.Add((r.GetInt32(0), r.GetString(1), r.GetDecimal(2)));
                }
            }
            catch (SqlException ex)
            {
                Db.ShowError("Loading products", ex);
                return;
            }

            for (int i = 0; i < _tiles.Count; i++)
            {
                bool has = i < found.Count;
                _tiles[i].Panel.Visible = has;
                if (!has) continue;
                _tileProducts[i] = found[i];
                _tiles[i].Name.Text = found[i].Name;
                _tiles[i].Price.Text = UiHelper.Money(found[i].Price);
            }
        }

        // ---------- cart ----------
        private int QtyInCart(int inventoryId)
        {
            foreach (DataRow row in _cart.Rows)
                if (Convert.ToInt32(row["InventoryID"]) == inventoryId)
                    return Convert.ToInt32(row["Qty"]);
            return 0;
        }

        private void AddToCart(int productId, string productName, decimal unitPrice)
        {
            // the in-stock size/color variants of this product (parameterized, read into a DataTable)
            DataTable variants;
            try
            {
                variants = Db.GetTable(
                    "SELECT i.InventoryID, s.SizeName + N' / ' + c.ColorName AS Variant, i.Quantity " +
                    "FROM Inventory i " +
                    "INNER JOIN Sizes s  ON s.SizeID  = i.SizeID " +
                    "INNER JOIN Colors c ON c.ColorID = i.ColorID " +
                    "WHERE i.ProductID = @p AND i.Quantity > 0 " +
                    "ORDER BY s.SizeID, c.ColorID",
                    new SqlParameter("@p", SqlDbType.Int) { Value = productId });
            }
            catch (SqlException ex)
            {
                Db.ShowError("Loading the product variants", ex);
                return;
            }

            // keep only what is still available after what is already in the cart
            var choices = new DataTable();
            choices.Columns.Add("InventoryID", typeof(int));
            choices.Columns.Add("Variant", typeof(string));
            choices.Columns.Add("Available", typeof(int));
            choices.Columns.Add("Label", typeof(string));
            foreach (DataRow v in variants.Rows)
            {
                int id = Convert.ToInt32(v["InventoryID"]);
                int available = Convert.ToInt32(v["Quantity"]) - QtyInCart(id);
                if (available <= 0) continue;
                string variant = Convert.ToString(v["Variant"]);
                choices.Rows.Add(id, variant, available, $"{variant}   ({available} in stock)");
            }

            if (choices.Rows.Count == 0)
            {
                MessageBox.Show($"'{productName}' is out of stock.", "Out of stock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (var dlg = new PickerDialog(productName, choices))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.InventoryId == 0) return;

                string item = $"{productName} - {dlg.Variant}";
                foreach (DataRow row in _cart.Rows)
                {
                    if (Convert.ToInt32(row["InventoryID"]) == dlg.InventoryId)
                    {
                        int qty = Convert.ToInt32(row["Qty"]) + dlg.Quantity;
                        row["Qty"] = qty;
                        row["LineTotal"] = unitPrice * qty;
                        UpdateTotal();
                        return;
                    }
                }
                _cart.Rows.Add(dlg.InventoryId, item, dlg.Quantity, unitPrice, unitPrice * dlg.Quantity);
                UpdateTotal();
            }
        }

        private decimal CartTotal()
        {
            decimal total = 0;
            foreach (DataRow row in _cart.Rows) total += Convert.ToDecimal(row["LineTotal"]);
            return total;
        }

        private void UpdateTotal()
        {
            lblTotal.Text = CartTotal().ToString("C2", UiHelper.US);
        }

        private void BtnRemoveItem_Click(object sender, EventArgs e)
        {
            if (!(_cartBs.Current is DataRowView drv))
            {
                MessageBox.Show("Select an item in the order first.", "Remove item", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            _cart.Rows.Remove(drv.Row);
            UpdateTotal();
        }

        // ---------- checkout: ONE transaction ----------
        private void BtnCheckout_Click(object sender, EventArgs e)
        {
            if (_cart.Rows.Count == 0)
            {
                MessageBox.Show("The order is empty. Add at least one product.", "Checkout", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (cmbPayment.SelectedIndex < 0 || string.IsNullOrWhiteSpace(cmbPayment.Text))
            {
                MessageBox.Show("Please choose a payment method.", "Checkout", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                cmbPayment.Focus();
                return;
            }

            decimal total = CartTotal();
            int saleId;

            using (SqlConnection con = Db.OpenConnectionOrNull())
            {
                if (con == null) return;

                // Operation group: (1) insert the sale  (2) for every line: reduce stock + insert the sale item.
                // Everything succeeds together (Commit) or nothing is saved (Rollback).
                SqlTransaction tx = con.BeginTransaction();
                try
                {
                    using (var cmd = new SqlCommand(
                        "INSERT INTO Sales (SaleDate, CustomerName, PaymentMethod, TotalAmount, UserID) " +
                        "VALUES (GETDATE(), NULL, @pay, @total, @user); SET @saleId = SCOPE_IDENTITY();", con, tx))
                    {
                        cmd.Parameters.Add("@pay", SqlDbType.NVarChar, 30).Value = cmbPayment.Text;
                        var pTotal = cmd.Parameters.Add("@total", SqlDbType.Decimal);
                        pTotal.Precision = 12;
                        pTotal.Scale = 2;
                        pTotal.Value = total;
                        cmd.Parameters.Add("@user", SqlDbType.Int).Value =
                            frmLogin.CurrentUserId > 0 ? (object)frmLogin.CurrentUserId : DBNull.Value;
                        var outId = cmd.Parameters.Add("@saleId", SqlDbType.Int);
                        outId.Direction = ParameterDirection.Output;
                        cmd.ExecuteNonQuery();
                        saleId = Convert.ToInt32(outId.Value);
                    }

                    foreach (DataRow line in _cart.Rows)
                    {
                        int inventoryId = Convert.ToInt32(line["InventoryID"]);
                        int qty = Convert.ToInt32(line["Qty"]);

                        // reduce the stock - fails (0 rows) when there is not enough left
                        using (var upd = new SqlCommand(
                            "UPDATE Inventory SET Quantity = Quantity - @qty WHERE InventoryID = @inv AND Quantity >= @qty", con, tx))
                        {
                            upd.Parameters.Add("@qty", SqlDbType.Int).Value = qty;
                            upd.Parameters.Add("@inv", SqlDbType.Int).Value = inventoryId;
                            if (upd.ExecuteNonQuery() == 0)
                                throw new InvalidOperationException("Not enough stock left for: " + line["Item"]);
                        }

                        using (var ins = new SqlCommand(
                            "INSERT INTO SaleItems (SaleID, InventoryID, Quantity, UnitPrice) VALUES (@sale, @inv, @qty, @price)", con, tx))
                        {
                            ins.Parameters.Add("@sale", SqlDbType.Int).Value = saleId;
                            ins.Parameters.Add("@inv", SqlDbType.Int).Value = inventoryId;
                            ins.Parameters.Add("@qty", SqlDbType.Int).Value = qty;
                            var pPrice = ins.Parameters.Add("@price", SqlDbType.Decimal);
                            pPrice.Precision = 10;
                            pPrice.Scale = 2;
                            pPrice.Value = Convert.ToDecimal(line["UnitPrice"]);
                            ins.ExecuteNonQuery();
                        }
                    }

                    tx.Commit();                                   // all steps worked
                }
                catch (InvalidOperationException ex)               // our own "not enough stock" failure
                {
                    RollbackQuietly(tx);
                    MessageBox.Show(ex.Message + "\n\nThe sale was cancelled and NO changes were saved (transaction rolled back).",
                        "Checkout cancelled", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                catch (SqlException ex)                            // any database error
                {
                    RollbackQuietly(tx);
                    Db.ShowError("Checkout (the transaction was rolled back, nothing was saved)", ex);
                    return;
                }
                finally
                {
                    tx.Dispose();
                }
            }

            var lines = new List<string>();
            foreach (DataRow row in _cart.Rows)
                lines.Add($"{row["Qty"]} x {row["Item"]}   {Convert.ToDecimal(row["LineTotal"]).ToString("C2", UiHelper.US)}");

            MessageBox.Show(
                $"Order #{saleId} completed!\n\n" + string.Join("\n", lines) +
                $"\n\nPayment: {cmbPayment.Text}\nTotal: {total.ToString("C2", UiHelper.US)}",
                "Receipt", MessageBoxButtons.OK, MessageBoxIcon.Information);

            _cart.Rows.Clear();
            UpdateTotal();
        }

        private static void RollbackQuietly(SqlTransaction tx)
        {
            try { tx.Rollback(); }
            catch (InvalidOperationException) { /* the transaction was already completed or the connection closed */ }
        }

        // ---------- small dialog: choose size/color + quantity ----------
        private sealed class PickerDialog : Form
        {
            private readonly ComboBox _variants = new ComboBox();
            private readonly NumericUpDown _qty = new NumericUpDown();

            public int InventoryId => _variants.SelectedValue is int v ? v : 0;
            public string Variant => _variants.SelectedItem is DataRowView r ? Convert.ToString(r["Variant"]) : "";
            public int Quantity => (int)_qty.Value;

            public PickerDialog(string productName, DataTable choices)
            {
                Text = "Add to order";
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterParent;
                MaximizeBox = false;
                MinimizeBox = false;
                ShowInTaskbar = false;
                ClientSize = new Size(340, 190);
                Font = new Font("Segoe UI", 9.5f);

                Controls.Add(new Label { Text = productName, Font = new Font("Segoe UI", 11f, FontStyle.Bold), Location = new Point(15, 12), AutoSize = true });
                Controls.Add(new Label { Text = "Size / color", Location = new Point(15, 48), AutoSize = true });

                _variants.DropDownStyle = ComboBoxStyle.DropDownList;
                _variants.DisplayMember = "Label";
                _variants.ValueMember = "InventoryID";
                _variants.Location = new Point(15, 68);
                _variants.Size = new Size(310, 28);
                _variants.SelectedIndexChanged += (s, e) => UpdateMax();
                _variants.DataSource = choices;
                Controls.Add(_variants);

                Controls.Add(new Label { Text = "Quantity", Location = new Point(15, 108), AutoSize = true });
                _qty.Minimum = 1;
                _qty.Maximum = 1;
                _qty.Value = 1;
                _qty.Location = new Point(15, 128);
                _qty.Size = new Size(120, 27);
                Controls.Add(_qty);

                var ok = new Button { Text = "Add", DialogResult = DialogResult.OK, Location = new Point(155, 140), Size = new Size(80, 32) };
                var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(245, 140), Size = new Size(80, 32) };
                Controls.Add(ok);
                Controls.Add(cancel);
                AcceptButton = ok;
                CancelButton = cancel;
                UpdateMax();
            }

            private void UpdateMax()
            {
                if (_variants.SelectedItem is DataRowView r)
                {
                    _qty.Maximum = Math.Max(1, Convert.ToInt32(r["Available"]));
                    if (_qty.Value > _qty.Maximum) _qty.Value = _qty.Maximum;
                }
            }
        }
    }
}
