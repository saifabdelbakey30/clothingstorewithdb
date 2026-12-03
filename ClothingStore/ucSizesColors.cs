using System.ComponentModel;
using System.Data;
using System.Drawing.Drawing2D;
using Microsoft.Data.SqlClient;

namespace ClothingStore
{
    /// <summary>
    /// Sizes &amp; Colors screen. Lists are read with SqlDataReader (connected access);
    /// add/delete use parameterized SqlCommand + ExecuteNonQuery.
    /// </summary>
    public partial class ucSizesColors : UserControl
    {
        /// <summary>One row of the Sizes / Colors tables, shown in a ListBox (ToString = display text).</summary>
        private class LookupItem
        {
            public int Id;
            public string Name;
            public string Hex;
            public override string ToString() => Name;
        }

        private Color _previewColor = Color.Black;

        public ucSizesColors()
        {
            InitializeComponent();
            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime) return;   // do not query the DB inside the Visual Studio designer

            // owner-drawn list so each colour shows a swatch (GDI+)
            lstColors.DrawMode = DrawMode.OwnerDrawFixed;
            lstColors.ItemHeight = 28;
            lstColors.DrawItem += LstColors_DrawItem;

            UiHelper.EnableDoubleBuffer(pnlColorPreview);
            pnlColorPreview.Paint += PnlColorPreview_Paint;

            LoadSizes(0);
            LoadColors(0);

            // ---- Event handling: sizes ----
            btnAddSize.Click += (s, e) => AddSize();
            btnDeleteSize.Click += (s, e) => DeleteSelected(lstSizes, "size", "Sizes", "SizeID");
            txtSize.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { AddSize(); e.SuppressKeyPress = true; }
            };

            // ---- Event handling: colours ----
            btnAddColor.Click += (s, e) => AddColor();
            btnDeleteColor.Click += (s, e) => DeleteSelected(lstColors, "color", "Colors", "ColorID");
            btnPickColor.Click += BtnPickColor_Click;
            txtColor.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { AddColor(); e.SuppressKeyPress = true; }
            };
            lstColors.SelectedIndexChanged += (s, e) =>
            {
                if (lstColors.SelectedItem is LookupItem item)
                {
                    _previewColor = GetColor(item);
                    pnlColorPreview.Invalidate();
                }
            };
        }

        // ---------- reading (SqlDataReader) ----------
        private void LoadSizes(int selectId)
        {
            try
            {
                lstSizes.Items.Clear();
                using (var con = Db.OpenConnection())
                using (var cmd = new SqlCommand("SELECT SizeID, SizeName FROM Sizes ORDER BY SizeID", con))
                using (SqlDataReader r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        var item = new LookupItem { Id = r.GetInt32(0), Name = r.GetString(1) };
                        int idx = lstSizes.Items.Add(item);
                        if (item.Id == selectId) lstSizes.SelectedIndex = idx;
                    }
                }
            }
            catch (SqlException ex)
            {
                Db.ShowError("Loading sizes", ex);
            }
        }

        private void LoadColors(int selectId)
        {
            try
            {
                lstColors.Items.Clear();
                using (var con = Db.OpenConnection())
                using (var cmd = new SqlCommand("SELECT ColorID, ColorName, HexCode FROM Colors ORDER BY ColorID", con))
                using (SqlDataReader r = cmd.ExecuteReader())
                {
                    while (r.Read())
                    {
                        var item = new LookupItem
                        {
                            Id = r.GetInt32(0),
                            Name = r.GetString(1),
                            Hex = r.IsDBNull(2) ? "#808080" : r.GetString(2).Trim()      // handle NULL values
                        };
                        int idx = lstColors.Items.Add(item);
                        if (item.Id == selectId) lstColors.SelectedIndex = idx;
                    }
                }
            }
            catch (SqlException ex)
            {
                Db.ShowError("Loading colors", ex);
            }
        }

        /// <summary>Counts rows with the same name (ExecuteScalar) - used for the duplicate check.</summary>
        private static bool Exists(string table, string column, string value)
        {
            // table / column names are fixed constants in this class (never user input); the value is a parameter
            using (var con = Db.OpenConnection())
            using (var cmd = new SqlCommand($"SELECT COUNT(*) FROM {table} WHERE {column} = @value", con))
            {
                cmd.Parameters.Add("@value", SqlDbType.NVarChar, 100).Value = value;
                return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
            }
        }

        // ---------- sizes (CREATE) ----------
        private void AddSize()
        {
            string size = txtSize.Text.Trim().ToUpperInvariant();
            if (size.Length == 0)
            {
                MessageBox.Show("Enter a size first.", "Missing data", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtSize.Focus();
                return;
            }
            if (size.Length > 20)
            {
                MessageBox.Show("A size can be at most 20 characters.", "Invalid size", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtSize.Focus();
                return;
            }

            try
            {
                if (Exists("Sizes", "SizeName", size))
                {
                    MessageBox.Show($"Size '{size}' already exists.", "Duplicate", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                int newId;
                using (var con = Db.OpenConnection())
                using (var cmd = new SqlCommand("INSERT INTO Sizes (SizeName) VALUES (@name); SET @newId = SCOPE_IDENTITY();", con))
                {
                    cmd.Parameters.Add("@name", SqlDbType.NVarChar, 20).Value = size;
                    var outId = cmd.Parameters.Add("@newId", SqlDbType.Int);
                    outId.Direction = ParameterDirection.Output;
                    cmd.ExecuteNonQuery();
                    newId = Convert.ToInt32(outId.Value);
                }
                LoadSizes(newId);              // refresh the list from the database
            }
            catch (SqlException ex)
            {
                Db.ShowError("Adding the size", ex);
                return;
            }
            txtSize.Clear();
            txtSize.Focus();
        }

        // ---------- colours (CREATE) ----------
        private void AddColor()
        {
            string name = txtColor.Text.Trim();
            if (name.Length == 0)
            {
                MessageBox.Show("Enter a color name first (or pick one).", "Missing data", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtColor.Focus();
                return;
            }
            if (name.Length > 40)
            {
                MessageBox.Show("A color name can be at most 40 characters.", "Invalid color", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtColor.Focus();
                return;
            }

            // work out the colour to store: a known name, an #RRGGBB code, or the colour picked in the dialog
            Color chosen = _previewColor;
            Color known = Color.FromName(name);
            if (known.IsKnownColor) chosen = known;
            else if (name.StartsWith("#"))
            {
                try { chosen = ColorTranslator.FromHtml(name); }
                catch (Exception) { chosen = _previewColor; }
            }
            string hex = $"#{chosen.R:X2}{chosen.G:X2}{chosen.B:X2}";

            try
            {
                if (Exists("Colors", "ColorName", name))
                {
                    MessageBox.Show($"Color '{name}' already exists.", "Duplicate", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }

                int newId;
                using (var con = Db.OpenConnection())
                using (var cmd = new SqlCommand(
                    "INSERT INTO Colors (ColorName, HexCode) VALUES (@name, @hex); SET @newId = SCOPE_IDENTITY();", con))
                {
                    cmd.Parameters.Add("@name", SqlDbType.NVarChar, 40).Value = name;
                    cmd.Parameters.Add("@hex", SqlDbType.Char, 7).Value = hex;
                    var outId = cmd.Parameters.Add("@newId", SqlDbType.Int);
                    outId.Direction = ParameterDirection.Output;
                    cmd.ExecuteNonQuery();
                    newId = Convert.ToInt32(outId.Value);
                }
                LoadColors(newId);
            }
            catch (SqlException ex)
            {
                Db.ShowError("Adding the color", ex);
                return;
            }
            txtColor.Clear();
            txtColor.Focus();
        }

        private void BtnPickColor_Click(object sender, EventArgs e)
        {
            using (var dlg = new ColorDialog { Color = _previewColor, FullOpen = true })
            {
                if (dlg.ShowDialog() != DialogResult.OK) return;
                _previewColor = dlg.Color;
                txtColor.Text = dlg.Color.IsNamedColor
                    ? dlg.Color.Name
                    : $"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}";
                pnlColorPreview.Invalidate();
            }
        }

        private static Color GetColor(LookupItem item)
        {
            try { return ColorTranslator.FromHtml(item.Hex ?? "#808080"); }
            catch (Exception) { return Color.Gray; }
        }

        // ---------- DELETE (sizes and colours) ----------
        private void DeleteSelected(ListBox list, string what, string table, string keyColumn)
        {
            if (!(list.SelectedItem is LookupItem item))
            {
                MessageBox.Show($"Select a {what} from the list first.", "Delete", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var answer = MessageBox.Show($"Delete {what} '{item.Name}'?", "Confirm delete",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;

            try
            {
                using (var con = Db.OpenConnection())
                using (var cmd = new SqlCommand($"DELETE FROM {table} WHERE {keyColumn} = @id", con))   // table/column are constants
                {
                    cmd.Parameters.Add("@id", SqlDbType.Int).Value = item.Id;
                    int rows = cmd.ExecuteNonQuery();
                    if (rows == 0)
                        MessageBox.Show($"This {what} no longer exists.", "Delete", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (SqlException ex) when (ex.Number == 547)
            {
                MessageBox.Show($"The {what} '{item.Name}' is used by inventory items, so it cannot be deleted.\n" +
                                "Remove those inventory items first.", "Cannot delete", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            catch (SqlException ex)
            {
                Db.ShowError($"Deleting the {what}", ex);
                return;
            }

            if (list == lstSizes) LoadSizes(0); else LoadColors(0);
        }

        // ---------- GDI+ drawing ----------
        private void LstColors_DrawItem(object sender, DrawItemEventArgs e)
        {
            e.DrawBackground();
            if (e.Index < 0) return;

            var item = (LookupItem)lstColors.Items[e.Index];
            string name = item.Name;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var swatch = new Rectangle(e.Bounds.X + 8, e.Bounds.Y + 4, 20, e.Bounds.Height - 8);
            using (var brush = new SolidBrush(GetColor(item)))
                g.FillEllipse(brush, swatch);
            using (var pen = new Pen(Color.FromArgb(156, 163, 175)))
                g.DrawEllipse(pen, swatch);

            TextRenderer.DrawText(g, name, e.Font,
                new Rectangle(e.Bounds.X + 38, e.Bounds.Y, e.Bounds.Width - 38, e.Bounds.Height),
                e.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            e.DrawFocusRectangle();
        }

        private void PnlColorPreview_Paint(object sender, PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            Rectangle r = pnlColorPreview.ClientRectangle;
            int d = Math.Max(10, Math.Min(r.Width, r.Height) - 8);
            var circle = new Rectangle(r.X + (r.Width - d) / 2, r.Y + (r.Height - d) / 2, d, d);

            using (var shadow = new SolidBrush(Color.FromArgb(40, 0, 0, 0)))
                g.FillEllipse(shadow, circle.X + 2, circle.Y + 3, d, d);
            using (var fill = new SolidBrush(_previewColor))
                g.FillEllipse(fill, circle);
            using (var pen = new Pen(Color.FromArgb(156, 163, 175), 2f))
                g.DrawEllipse(pen, circle);

            // glossy highlight
            var gloss = new Rectangle(circle.X + d / 6, circle.Y + d / 8, d / 2, d / 3);
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(gloss);
                using (var shine = new LinearGradientBrush(gloss, Color.FromArgb(120, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90f))
                    g.FillPath(shine, path);
            }
        }
    }
}
