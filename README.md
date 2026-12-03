# Urban Wear - Clothing Store Manager (CS312)

Windows Forms (.NET 8) application for managing a clothing store.

## Windows Forms Controls & Event Handling
- Login with validation (`ErrorProvider`) and "Remember me"
- Main window with sidebar navigation between 6 UserControls
- Products: Add / Update / Delete, search + category filter, image picker, numeric-only price box
- Sizes & Colors: add/delete with duplicate checks, `ColorDialog`
- Inventory: filters, add/remove stock with validation, status colours
- Sales: add to order, cart, remove item, total, payment method, checkout receipt
- Reports: report type + date range, CSV export (`SaveFileDialog`)

## GDI+ / Graphics / Visualization
- Reports: bar chart + trend line drawn with `Graphics` in the `Paint` event
- Dashboard: KPI card accents + sparklines and a donut chart
- Login: gradient bar and T-shirt logo drawn with `GraphicsPath`
- Inventory: stock-level bars drawn inside grid cells (`CellPainting`)
- Sizes & Colors: owner-drawn colour list and glossy colour preview
- Products: placeholder image drawn with GDI+


---

# Database Module (ADO.NET)

Windows Forms + **SQL Server** through **ADO.NET (`Microsoft.Data.SqlClient`)**.
The screens and layout are unchanged; only the data source moved from in-memory lists to the database.

## How to run
1. Open `ClothingStore.sln` in **Visual Studio 2022** (NuGet restores `Microsoft.Data.SqlClient` automatically).
2. Press **F5**. On first start the app finds a SQL Server instance (tries `(localdb)\MSSQLLocalDB`, `.\SQLEXPRESS`,
   `localhost`) and **creates the database `UrbanWearDB`, all tables and the sample data automatically**
   (it runs the embedded script `ClothingStore/Database/ClothingStore.sql`).
3. Login: username `sara`, password `2005` (stored in the `Users` table as a SHA-256 hash).

Manual setup (optional): run `Database/ClothingStore.sql` in SSMS / Azure Data Studio (it is idempotent).
Different server? Set the environment variable `URBANWEAR_SERVER` (server name) or `URBANWEAR_CONN` (full connection string).
All data is persistent: close and reopen the app and nothing is lost.

## Database design (`UrbanWearDB`)
```
Users(UserID PK, Username UQ, PasswordHash, FullName)
Categories(CategoryID PK, Name UQ)
Products(ProductID PK, Name UQ, CategoryID FK->Categories, Price CHECK>0, ImageData VARBINARY NULL, CreatedAt)
Sizes(SizeID PK, SizeName UQ)
Colors(ColorID PK, ColorName UQ, HexCode)
Inventory(InventoryID PK, ProductID FK->Products (cascade), SizeID FK->Sizes, ColorID FK->Colors,
          Quantity CHECK>=0, UQ(ProductID,SizeID,ColorID))
Sales(SaleID PK, SaleDate, CustomerName NULL, PaymentMethod, TotalAmount CHECK>=0, UserID FK->Users)
SaleItems(SaleItemID PK, SaleID FK->Sales (cascade), InventoryID FK->Inventory, Quantity CHECK>0, UnitPrice)
```
Sample data: 1 user, 4 categories, 7 sizes, 5 colors, 8 products, 16 inventory variants and 15 sales from the last 7 days.

## Where each requirement is implemented
| Requirement | Where |
|---|---|
| Connection string, `SqlConnection`, open/close with `using`, connection errors | `Db.cs` (`EnsureDatabase`, `OpenConnection`, `Describe`), `Program.cs` |
| `ExecuteReader` (many rows) | `ucSizesColors.LoadSizes/LoadColors`, `ucSales.LoadTiles`, `ucDashboard.LoadDashboard` |
| `ExecuteScalar` (count/sum/single value) | `frmLogin`, `ucDashboard` KPI cards, duplicate checks in `ucProducts`, `ucInventory`, `ucSizesColors`, product picture |
| CRUD with `ExecuteNonQuery` + affected rows | **Products** (`ucProducts`: Add/Update/Delete), **Inventory** (`ucInventory`: Add / Remove stock = UPDATE), **Sizes & Colors** (add/delete), **Sales** (insert) |
| Parameterized SQL everywhere | all `cmd.Parameters.Add(..., SqlDbType.X)` calls - no string concatenation with user input |
| Search + filtering (in SQL) | Products: name search + category filter; Inventory: name search + size + color filters; Sales: product search; Reports: date range |
| `DataTable` / `SqlDataAdapter.Fill` (disconnected) vs `SqlDataReader` (connected) | `Db.GetTable`, `ucProducts.ReloadProducts`, `ucInventory.ReloadInventory`, `ucReports.GenerateReport` |
| Data binding (`BindingSource`, `DataBindings`) | Products: grid + name/category/price controls bound to the selected record; Inventory, Sales cart, Reports, Dashboard grids bound to DataTables |
| `DataGridView` | every screen |
| Refresh after Insert/Update/Delete | each operation re-queries the database and rebinds (`ReloadProducts(id)`, `ReloadInventory(id)`, `LoadSizes`, ...) |
| Record selection and editing | Products: select row -> values load into controls -> edit -> Update (by Primary Key) |
| Input validation | empty/too long names, invalid price, missing category/payment, duplicates, stock limits, date range |
| Exception handling (`try/catch/SqlException/finally`) | every DB call; `Db.Describe` maps error numbers (duplicate 2627/2601, constraint 547, NULL 515, connection, missing table...) to clear messages |
| **Transaction** (`BeginTransaction`, `Commit`, `Rollback`) | `ucSales.BtnCheckout_Click`: insert sale + for every line (reduce stock + insert sale item) as one unit |
| Reports / statistics / charts | `ucReports` (sales per day, inventory by category, top products + totals/averages + GDI+ bar chart + CSV export); `ucDashboard` (KPIs, sparklines, donut chart, recent sales, low stock) |

## How to test the transaction (Commit and Rollback)
* **Commit:** Sales -> *Add to order* (choose size/color) -> *Checkout*. A row appears in `Sales` and `SaleItems`
  and the stock goes down in Inventory.
* **Rollback:** add an item to the order, then in SSMS set that variant's stock to 0
  (`UPDATE Inventory SET Quantity = 0 WHERE InventoryID = <id>`), and press *Checkout*.
  The stock update fails inside the transaction, everything is rolled back and **no** row is added to `Sales`/`SaleItems`.

