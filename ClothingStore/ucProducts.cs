using System.ComponentModel;
using System.Data;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using Microsoft.Data.SqlClient;

namespace ClothingStore
{
    /// <summary>
    /// Products screen - full CRUD against the Products table.
    /// Disconnected access (SqlDataAdapter + DataTable + BindingSource) fills the grid;
    /// connected access (SqlCommand) performs Insert / Update / Delete / single-value reads.
    /// </summary>
    public partial class ucProducts : UserControl
    {
        private const int MaxImageBytes = 2 * 1024 * 1024;

        private readonly BindingSource _bs = new BindingSource();   // sits between the DataTable and the controls
        private DataTable _products = new DataTable();
        private byte[] _imageBytes;                                  // picture currently shown (may be null)
        private bool _newMode;                                       // true after "New / clear form"

        public ucProducts()
        {
            InitializeComponent();
            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime) return;   // do not query the DB inside the Visual Studio designer

            // ---- DataGridView: bound to the BindingSource, columns map to DataTable columns ----
            dgvProducts.AutoGenerateColumns = false;
            dgvProducts.AllowUserToAddRows = false;
            dgvProducts.ReadOnly = true;
            dgvProducts.MultiSelect = false;
            dgvProducts.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            dgvProductsCol0.DataPropertyName = "ProductID";
            dgvProductsCol1.DataPropertyName = "Name";
            dgvProductsCol2.DataPropertyName = "CategoryName";
            dgvProductsCol3.DataPropertyName = "Price";
            dgvProductsCol3.DefaultCellStyle.Format = "C2";
            dgvProductsCol3.DefaultCellStyle.FormatProvider = UiHelper.US;
            dgvProducts.DataSource = _bs;

            picProduct.SizeMode = PictureBoxSizeMode.Zoom;

            LoadCategoryLists();

            // ---- Data binding: selected record -> controls (one way; saving is done with SQL) ----
            txtName.DataBindings.Add("Text", _bs, "Name", false, DataSourceUpdateMode.Never);
            cmbCategory.DataBindings.Add("SelectedValue", _bs, "CategoryID", true, DataSourceUpdateMode.Never);
            txtPrice.DataBindings.Add(new Binding("Text", _bs, "Price", true, DataSourceUpdateMode.Never) { FormatString = "0.00" });

            ReloadProducts(0);

            // ---- Event handling ----
            _bs.CurrentChanged += (s, e) => { if (!_newMode) ShowImageForCurrent(); };
            dgvProducts.CellClick += (s, e) =>
            {
                if (e.RowIndex < 0) return;
                _newMode = false;
                _bs.ResetCurrentItem();       // reload the clicked record into the controls
                ShowImageForCurrent();
            };
            btnAdd.Click += BtnAdd_Click;
            btnUpdate.Click += BtnUpdate_Click;
            btnDelete.Click += BtnDelete_Click;
            btnSearch.Click += (s, e) => ReloadProducts(CurrentId);
            txtSearch.TextChanged += (s, e) => ReloadProducts(CurrentId);
            cmbFilterCategory.SelectedIndexChanged += (s, e) => ReloadProducts(CurrentId);
            btnChoosePicture.Click += BtnChoosePicture_Click;
            txtPrice.KeyPress += TxtPrice_KeyPress;
            txtSearch.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { ReloadProducts(CurrentId); e.SuppressKeyPress = true; }
            };

            // ---- GDI+ ----
            picProduct.Paint += PicProduct_Paint;
        }

        // ---------- helpers ----------
        /// <summary>Primary key of the record currently selected in the grid (0 = none).</summary>
        private int CurrentId =>
            _bs.Current is DataRowView drv ? Convert.ToInt32(drv["ProductID"]) : 0;

        private void LoadCategoryLists()
        {
            try
            {
                DataTable cats = Db.GetTable("SELECT CategoryID, Name FROM Categories ORDER BY Name");

                // filter combo gets an extra "All categories" row (ID 0)
                DataTable withAll = cats.Copy();
                DataRow all = withAll.NewRow();
                all["CategoryID"] = 0;
                all["Name"] = "All categories";
                withAll.Rows.InsertAt(all, 0);

                cmbFilterCategory.Items.Clear();
                cmbFilterCategory.DisplayMember = "Name";
                cmbFilterCategory.ValueMember = "CategoryID";
                cmbFilterCategory.DataSource = withAll;

                cmbCategory.Items.Clear();
                cmbCategory.DisplayMember = "Name";
                cmbCategory.ValueMember = "CategoryID";
                cmbCategory.DataSource = cats;
            }
            catch (SqlException ex)
            {
                Db.ShowError("Loading categories", ex);
            }
        }

        /// <summary>Loads products (search + category filter, both parameterized) and rebinds the grid.</summary>
        private void ReloadProducts(int selectId)
        {
            const string sql =
                "SELECT p.ProductID, p.Name, p.CategoryID, c.Name AS CategoryName, p.Price " +
                "FROM Products p INNER JOIN Categories c ON c.CategoryID = p.CategoryID " +
                "WHERE (@search = N'' OR p.Name LIKE N'%' + @search + N'%') " +
                "  AND (@cat = 0 OR p.CategoryID = @cat) " +
                "ORDER BY p.ProductID";

            int cat = cmbFilterCategory.SelectedValue is int v ? v : 0;
            try
            {
                var table = new DataTable();
                using (var con = new SqlConnection(Db.ConnectionString))
                using (var cmd = new SqlCommand(sql, con))
                using (var adapter = new SqlDataAdapter(cmd))
                {
                    cmd.Parameters.Add("@search", SqlDbType.NVarChar, 100).Value = txtSearch.Text.Trim();
                    cmd.Parameters.Add("@cat", SqlDbType.Int).Value = cat;
                    adapter.Fill(table);                 // disconnected: data now lives in the DataTable
                }

                _newMode = false;
                _products = table;
                _bs.DataSource = _products;              // re-bind -> grid and controls refresh

                if (selectId > 0)
                {
                    int idx = _bs.Find("ProductID", selectId);
                    if (idx >= 0) _bs.Position = idx;
                }
                ShowImageForCurrent();
            }
            catch (SqlException ex)
            {
                Db.ShowError("Loading products", ex);
            }
        }

        private void ClearForm()
        {
            _newMode = true;
            dgvProducts.ClearSelection();
            txtName.Clear();
            txtPrice.Clear();
            if (cmbCategory.Items.Count > 0) cmbCategory.SelectedIndex = 0;
            SetPicture(null);
            txtName.Focus();
        }

        // ---------- input validation ----------
        private bool ValidateInput(int excludeId, out string name, out int categoryId, out decimal price)
        {
            name = txtName.Text.Trim();
            categoryId = 0;
            price = 0;

            if (name.Length == 0)
            {
                MessageBox.Show("Please enter the product name.", "Missing data", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtName.Focus();
                return false;
            }
            if (name.Length > 100)
            {
                MessageBox.Show("The product name can be at most 100 characters.", "Invalid name", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtName.Focus();
                return false;
            }
            if (!(cmbCategory.SelectedValue is int cid))
            {
                MessageBox.Show("Please choose a category.", "Missing selection", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                cmbCategory.Focus();
                return false;
            }
            categoryId = cid;
            if (!UiHelper.TryParseMoney(txtPrice.Text, out price) || price <= 0 || price > 99999999.99m)
            {
                MessageBox.Show("Please enter a valid price greater than zero.", "Invalid price", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtPrice.Focus();
                return false;
            }
            price = Math.Round(price, 2);

            // duplicate product name? (ExecuteScalar returns a single value: the count)
            try
            {
                using (var con = Db.OpenConnection())
                using (var cmd = new SqlCommand("SELECT COUNT(*) FROM Products WHERE Name = @name AND ProductID <> @id", con))
                {
                    cmd.Parameters.Add("@name", SqlDbType.NVarChar, 100).Value = name;
                    cmd.Parameters.Add("@id", SqlDbType.Int).Value = excludeId;
                    if (Convert.ToInt32(cmd.ExecuteScalar()) > 0)
                    {
                        MessageBox.Show($"A product named '{name}' already exists.", "Duplicate", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        txtName.Focus();
                        return false;
                    }
                }
            }
            catch (SqlException ex)
            {
                Db.ShowError("Checking the product name", ex);
                return false;
            }
            return true;
        }

        private void AddParameters(SqlCommand cmd, string name, int categoryId, decimal price)
        {
            cmd.Parameters.Add("@name", SqlDbType.NVarChar, 100).Value = name;
            cmd.Parameters.Add("@cat", SqlDbType.Int).Value = categoryId;
            var p = cmd.Parameters.Add("@price", SqlDbType.Decimal);
            p.Precision = 10;
            p.Scale = 2;
            p.Value = price;
            cmd.Parameters.Add("@img", SqlDbType.VarBinary, -1).Value = (object)_imageBytes ?? DBNull.Value;   // NULL when no picture
        }

        // ---------- CRUD ----------
        // CREATE
        private void BtnAdd_Click(object sender, EventArgs e)
        {
            if (!ValidateInput(0, out string name, out int categoryId, out decimal price)) return;

            int newId;
            try
            {
                using (var con = Db.OpenConnection())
                using (var cmd = new SqlCommand(
                    "INSERT INTO Products (Name, CategoryID, Price, ImageData) VALUES (@name, @cat, @price, @img); " +
                    "SET @newId = SCOPE_IDENTITY();", con))
                {
                    AddParameters(cmd, name, categoryId, price);
                    var outId = cmd.Parameters.Add("@newId", SqlDbType.Int);
                    outId.Direction = ParameterDirection.Output;

                    int rows = cmd.ExecuteNonQuery();                 // number of affected rows
                    if (rows != 1) { MessageBox.Show("The product was not added.", "Add", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                    newId = Convert.ToInt32(outId.Value);
                }
            }
            catch (SqlException ex)
            {
                Db.ShowError("Adding the product", ex);
                return;
            }

            cmbFilterCategory.SelectedIndex = 0;          // make sure the new row is visible
            txtSearch.Clear();
            ReloadProducts(newId);                       // refresh from the database
            MessageBox.Show($"Product '{name}' was added.", "Add", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // UPDATE
        private void BtnUpdate_Click(object sender, EventArgs e)
        {
            int id = CurrentId;
            if (_newMode || id == 0)
            {
                MessageBox.Show("Select a product from the list first.", "Update", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!ValidateInput(id, out string name, out int categoryId, out decimal price)) return;

            try
            {
                using (var con = Db.OpenConnection())
                using (var cmd = new SqlCommand(
                    "UPDATE Products SET Name = @name, CategoryID = @cat, Price = @price, ImageData = @img " +
                    "WHERE ProductID = @id", con))
                {
                    AddParameters(cmd, name, categoryId, price);
                    cmd.Parameters.Add("@id", SqlDbType.Int).Value = id;

                    int rows = cmd.ExecuteNonQuery();
                    if (rows == 0)
                    {
                        MessageBox.Show("This product no longer exists (it may have been deleted).", "Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        ReloadProducts(0);
                        return;
                    }
                }
            }
            catch (SqlException ex)
            {
                Db.ShowError("Updating the product", ex);
                return;
            }

            ReloadProducts(id);
            MessageBox.Show("Product updated.", "Update", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // DELETE
        private void BtnDelete_Click(object sender, EventArgs e)
        {
            int id = CurrentId;
            if (_newMode || id == 0)
            {
                MessageBox.Show("Select a product from the list first.", "Delete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var answer = MessageBox.Show($"Delete '{txtName.Text}'?", "Confirm delete",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;

            try
            {
                using (var con = Db.OpenConnection())
                using (var cmd = new SqlCommand("DELETE FROM Products WHERE ProductID = @id", con))
                {
                    cmd.Parameters.Add("@id", SqlDbType.Int).Value = id;
                    int rows = cmd.ExecuteNonQuery();
                    if (rows == 0)
                        MessageBox.Show("This product no longer exists.", "Delete", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (SqlException ex) when (ex.Number == 547)
            {
                MessageBox.Show("This product cannot be deleted because it already appears in past sales.",
                    "Cannot delete", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            catch (SqlException ex)
            {
                Db.ShowError("Deleting the product", ex);
                return;
            }

            ReloadProducts(0);
            ClearForm();
        }

        // Only digits and one decimal point in the price box.
        private void TxtPrice_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (char.IsControl(e.KeyChar)) return;
            if (char.IsDigit(e.KeyChar)) return;
            if (e.KeyChar == '.' && !txtPrice.Text.Contains('.')) return;
            e.Handled = true;
        }

        // ---------- picture (stored in the ImageData VARBINARY(MAX) column) ----------
        private void ShowImageForCurrent()
        {
            int id = CurrentId;
            if (id == 0) { SetPicture(null); return; }
            try
            {
                using (var con = Db.OpenConnection())
                using (var cmd = new SqlCommand("SELECT ImageData FROM Products WHERE ProductID = @id", con))
                {
                    cmd.Parameters.Add("@id", SqlDbType.Int).Value = id;
                    object o = cmd.ExecuteScalar();            // byte[] or DBNull (no picture saved)
                    if (!SetPicture(o is byte[] bytes ? bytes : null)) SetPicture(null);
                }
            }
            catch (SqlException ex)
            {
                Db.ShowError("Loading the product picture", ex);
            }
        }

        /// <summary>Shows the picture (null clears it). Returns false when the bytes are not a valid image.</summary>
        private bool SetPicture(byte[] data)
        {
            Image img = null;
            if (data != null)
            {
                try
                {
                    using (var ms = new MemoryStream(data))
                    using (var tmp = Image.FromStream(ms))
                        img = new Bitmap(tmp);               // copy, so the stream can be closed
                }
                catch (ArgumentException)
                {
                    return false;
                }
            }
            var old = picProduct.Image;
            picProduct.Image = img;
            old?.Dispose();
            _imageBytes = data;
            picProduct.Invalidate();
            return true;
        }

        private void BtnChoosePicture_Click(object sender, EventArgs e)
        {
            using (var dlg = new OpenFileDialog { Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif", Title = "Choose product picture" })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                try
                {
                    byte[] data = File.ReadAllBytes(dlg.FileName);
                    if (data.Length > MaxImageBytes)
                    {
                        MessageBox.Show("Please choose a picture smaller than 2 MB.", "Picture too large", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    if (!SetPicture(data))
                        MessageBox.Show("This file could not be loaded as an image.", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    else
                        MessageBox.Show("Picture selected. Click Add or Update to save it in the database.", "Picture", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    MessageBox.Show("The file could not be read: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        // Placeholder drawn with GDI+ while no picture is selected.
        private void PicProduct_Paint(object sender, PaintEventArgs e)
        {
            if (picProduct.Image != null) return;

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            Rectangle r = picProduct.ClientRectangle;

            using (var bg = new LinearGradientBrush(r, Color.FromArgb(243, 246, 250), Color.FromArgb(219, 234, 254), 90f))
                g.FillRectangle(bg, r);
            using (var pen = new Pen(Color.FromArgb(147, 197, 253), 2f) { DashStyle = DashStyle.Dash })
                g.DrawRectangle(pen, 3, 3, r.Width - 7, r.Height - 7);

            float scale = Math.Max(0.5f, Math.Min(r.Width, r.Height) / 140f);
            UiHelper.DrawShirt(g, r.Width / 2f, r.Height / 2f - 30 * scale, scale,
                Color.FromArgb(96, 165, 250), Color.FromArgb(37, 99, 235));

            using (var f = new Font("Segoe UI", 8.5f))
            using (var b = new SolidBrush(Color.FromArgb(107, 114, 128)))
            {
                var fmt = new StringFormat { Alignment = StringAlignment.Center };
                g.DrawString("No picture", f, b, new RectangleF(0, r.Height / 2f + 25 * scale, r.Width, 20), fmt);
            }
        }
    }
}
