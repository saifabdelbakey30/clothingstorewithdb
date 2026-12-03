/* =====================================================================
   Urban Wear - Clothing Store Manager (CS312)
   Database creation script (SQL Server / LocalDB / SQL Express)

   - Safe to run more than once (idempotent).
   - The application runs this script automatically on first start,
     but you can also run it manually in SSMS / Azure Data Studio.
   ===================================================================== */

IF DB_ID(N'UrbanWearDB') IS NULL
    CREATE DATABASE [UrbanWearDB];
GO

USE [UrbanWearDB];
GO

/* ------------------------------ Users ------------------------------ */
IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
CREATE TABLE dbo.Users
(
    UserID       INT IDENTITY(1,1) CONSTRAINT PK_Users PRIMARY KEY,
    Username     NVARCHAR(50)  NOT NULL CONSTRAINT UQ_Users_Username UNIQUE,
    PasswordHash CHAR(64)      NOT NULL,           -- SHA-256 (hex)
    FullName     NVARCHAR(100) NULL
);
GO

/* ---------------------------- Categories --------------------------- */
IF OBJECT_ID(N'dbo.Categories', N'U') IS NULL
CREATE TABLE dbo.Categories
(
    CategoryID INT IDENTITY(1,1) CONSTRAINT PK_Categories PRIMARY KEY,
    Name       NVARCHAR(50) NOT NULL CONSTRAINT UQ_Categories_Name UNIQUE
);
GO

/* ----------------------------- Products ---------------------------- */
IF OBJECT_ID(N'dbo.Products', N'U') IS NULL
CREATE TABLE dbo.Products
(
    ProductID  INT IDENTITY(101,1) CONSTRAINT PK_Products PRIMARY KEY,
    Name       NVARCHAR(100)  NOT NULL,
    CategoryID INT            NOT NULL
        CONSTRAINT FK_Products_Categories REFERENCES dbo.Categories(CategoryID),
    Price      DECIMAL(10,2)  NOT NULL CONSTRAINT CK_Products_Price CHECK (Price > 0),
    ImageData  VARBINARY(MAX) NULL,                -- optional picture (NULL allowed)
    CreatedAt  DATETIME       NOT NULL CONSTRAINT DF_Products_CreatedAt DEFAULT (GETDATE()),
    CONSTRAINT UQ_Products_Name UNIQUE (Name)
);
GO

/* ------------------------------ Sizes ------------------------------ */
IF OBJECT_ID(N'dbo.Sizes', N'U') IS NULL
CREATE TABLE dbo.Sizes
(
    SizeID   INT IDENTITY(1,1) CONSTRAINT PK_Sizes PRIMARY KEY,
    SizeName NVARCHAR(20) NOT NULL CONSTRAINT UQ_Sizes_SizeName UNIQUE
);
GO

/* ------------------------------ Colors ----------------------------- */
IF OBJECT_ID(N'dbo.Colors', N'U') IS NULL
CREATE TABLE dbo.Colors
(
    ColorID   INT IDENTITY(1,1) CONSTRAINT PK_Colors PRIMARY KEY,
    ColorName NVARCHAR(40) NOT NULL CONSTRAINT UQ_Colors_ColorName UNIQUE,
    HexCode   CHAR(7)      NOT NULL CONSTRAINT DF_Colors_Hex DEFAULT ('#808080')
);
GO

/* ---------------------------- Inventory ---------------------------- */
/* One row per product + size + color combination (a "variant").       */
IF OBJECT_ID(N'dbo.Inventory', N'U') IS NULL
CREATE TABLE dbo.Inventory
(
    InventoryID INT IDENTITY(1,1) CONSTRAINT PK_Inventory PRIMARY KEY,
    ProductID   INT NOT NULL
        CONSTRAINT FK_Inventory_Products REFERENCES dbo.Products(ProductID) ON DELETE CASCADE,
    SizeID      INT NOT NULL
        CONSTRAINT FK_Inventory_Sizes  REFERENCES dbo.Sizes(SizeID),
    ColorID     INT NOT NULL
        CONSTRAINT FK_Inventory_Colors REFERENCES dbo.Colors(ColorID),
    Quantity    INT NOT NULL CONSTRAINT CK_Inventory_Qty CHECK (Quantity >= 0),
    CONSTRAINT UQ_Inventory_Variant UNIQUE (ProductID, SizeID, ColorID)
);
GO

/* ------------------------------- Sales ----------------------------- */
IF OBJECT_ID(N'dbo.Sales', N'U') IS NULL
CREATE TABLE dbo.Sales
(
    SaleID        INT IDENTITY(1001,1) CONSTRAINT PK_Sales PRIMARY KEY,
    SaleDate      DATETIME      NOT NULL CONSTRAINT DF_Sales_Date DEFAULT (GETDATE()),
    CustomerName  NVARCHAR(100) NULL,              -- NULL = walk-in customer
    PaymentMethod NVARCHAR(30)  NOT NULL,
    TotalAmount   DECIMAL(12,2) NOT NULL CONSTRAINT CK_Sales_Total CHECK (TotalAmount >= 0),
    UserID        INT NULL
        CONSTRAINT FK_Sales_Users REFERENCES dbo.Users(UserID)
);
GO

/* ----------------------------- SaleItems --------------------------- */
IF OBJECT_ID(N'dbo.SaleItems', N'U') IS NULL
CREATE TABLE dbo.SaleItems
(
    SaleItemID  INT IDENTITY(1,1) CONSTRAINT PK_SaleItems PRIMARY KEY,
    SaleID      INT NOT NULL
        CONSTRAINT FK_SaleItems_Sales REFERENCES dbo.Sales(SaleID) ON DELETE CASCADE,
    InventoryID INT NOT NULL
        CONSTRAINT FK_SaleItems_Inventory REFERENCES dbo.Inventory(InventoryID),
    Quantity    INT NOT NULL CONSTRAINT CK_SaleItems_Qty CHECK (Quantity > 0),
    UnitPrice   DECIMAL(10,2) NOT NULL CONSTRAINT CK_SaleItems_Price CHECK (UnitPrice >= 0)
);
GO

/* Helpful indexes for searching / reporting */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Products_Category')
    CREATE INDEX IX_Products_Category ON dbo.Products(CategoryID);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Sales_Date')
    CREATE INDEX IX_Sales_Date ON dbo.Sales(SaleDate);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SaleItems_Sale')
    CREATE INDEX IX_SaleItems_Sale ON dbo.SaleItems(SaleID);
GO

/* =====================================================================
   SAMPLE / INITIAL DATA  (inserted only when the table is empty)
   ===================================================================== */

/* Login: username  sara   password  2005  (stored as SHA-256 hash) */
IF NOT EXISTS (SELECT 1 FROM dbo.Users)
    INSERT INTO dbo.Users (Username, PasswordHash, FullName)
    VALUES (N'sara', CONVERT(CHAR(64), HASHBYTES('SHA2_256', '2005'), 2), N'Sara');
GO

IF NOT EXISTS (SELECT 1 FROM dbo.Categories)
    INSERT INTO dbo.Categories (Name) VALUES (N'Men'), (N'Women'), (N'Kids'), (N'Accessories');
GO

IF NOT EXISTS (SELECT 1 FROM dbo.Sizes)
    INSERT INTO dbo.Sizes (SizeName)
    VALUES (N'S'), (N'M'), (N'L'), (N'XL'), (N'XXL'), (N'32'), (N'6Y');
GO

IF NOT EXISTS (SELECT 1 FROM dbo.Colors)
    INSERT INTO dbo.Colors (ColorName, HexCode)
    VALUES (N'Black', '#000000'), (N'White', '#FFFFFF'), (N'Blue', '#4169E1'),
           (N'Red', '#DC143C'),   (N'Green', '#2E8B57');
GO

/* Products 101..108 (identity starts at 101) */
IF NOT EXISTS (SELECT 1 FROM dbo.Products)
    INSERT INTO dbo.Products (Name, CategoryID, Price)
    SELECT v.Name, c.CategoryID, v.Price
    FROM (VALUES
        (N'Black hoodie', N'Men',         45.00),
        (N'Slim jeans',   N'Men',         55.00),
        (N'Floral dress', N'Women',       60.00),
        (N'Kids tee',     N'Kids',        15.00),
        (N'Leather jacket', N'Men',       95.00),
        (N'Silk scarf',   N'Accessories', 25.00),
        (N'Summer blouse', N'Women',      38.00),
        (N'Baseball cap', N'Accessories', 18.00)
    ) AS v(Name, CatName, Price)
    JOIN dbo.Categories c ON c.Name = v.CatName;
GO

/* Inventory (variants) */
IF NOT EXISTS (SELECT 1 FROM dbo.Inventory)
    INSERT INTO dbo.Inventory (ProductID, SizeID, ColorID, Quantity)
    SELECT p.ProductID, s.SizeID, c.ColorID, v.Qty
    FROM (VALUES
        (N'Black hoodie',   N'M',  N'Black', 2),
        (N'Black hoodie',   N'L',  N'Black', 18),
        (N'Black hoodie',   N'XL', N'Blue',  12),
        (N'Slim jeans',     N'32', N'Blue',  4),
        (N'Slim jeans',     N'L',  N'Black', 20),
        (N'Floral dress',   N'S',  N'Red',   25),
        (N'Floral dress',   N'M',  N'Red',   5),
        (N'Kids tee',       N'6Y', N'White', 40),
        (N'Kids tee',       N'6Y', N'Green', 22),
        (N'Leather jacket', N'L',  N'Black', 9),
        (N'Leather jacket', N'XL', N'Black', 14),
        (N'Silk scarf',     N'S',  N'Red',   30),
        (N'Summer blouse',  N'M',  N'White', 16),
        (N'Summer blouse',  N'S',  N'Blue',  3),
        (N'Baseball cap',   N'L',  N'Black', 35),
        (N'Baseball cap',   N'M',  N'White', 28)
    ) AS v(Prod, Sz, Col, Qty)
    JOIN dbo.Products p ON p.Name = v.Prod
    JOIN dbo.Sizes    s ON s.SizeName = v.Sz
    JOIN dbo.Colors   c ON c.ColorName = v.Col;
GO

/* Sales history for the last 7 days (so reports/dashboard have data) */
IF NOT EXISTS (SELECT 1 FROM dbo.Sales)
BEGIN
    DECLARE @u INT = (SELECT TOP 1 UserID FROM dbo.Users);

    /* day offset, customer, payment, then one or two items:
       (product, size, color, qty)                                          */
    DECLARE @Orders TABLE (N INT IDENTITY(1,1), DayOff INT, Cust NVARCHAR(100), Pay NVARCHAR(30),
                           P1 NVARCHAR(100), S1 NVARCHAR(20), C1 NVARCHAR(40), Q1 INT,
                           P2 NVARCHAR(100), S2 NVARCHAR(20), C2 NVARCHAR(40), Q2 INT);

    INSERT INTO @Orders (DayOff, Cust, Pay, P1, S1, C1, Q1, P2, S2, C2, Q2) VALUES
        (6, N'Sara A.',  N'Card',          N'Black hoodie',  N'L',  N'Black', 1, N'Baseball cap', N'L', N'Black', 1),
        (6, NULL,        N'Cash',          N'Kids tee',      N'6Y', N'White', 2, NULL, NULL, NULL, NULL),
        (5, N'Omar K.',  N'Card',          N'Leather jacket',N'L',  N'Black', 1, NULL, NULL, NULL, NULL),
        (5, NULL,        N'Cash',          N'Slim jeans',    N'L',  N'Black', 1, N'Silk scarf', N'S', N'Red', 1),
        (4, N'Mona H.',  N'Mobile wallet', N'Floral dress',  N'S',  N'Red',   1, NULL, NULL, NULL, NULL),
        (4, NULL,        N'Cash',          N'Summer blouse', N'M',  N'White', 2, NULL, NULL, NULL, NULL),
        (3, N'Ali M.',   N'Card',          N'Black hoodie',  N'XL', N'Blue',  2, NULL, NULL, NULL, NULL),
        (3, NULL,        N'Cash',          N'Baseball cap',  N'M',  N'White', 3, NULL, NULL, NULL, NULL),
        (2, N'Laila S.', N'Card',          N'Floral dress',  N'M',  N'Red',   1, N'Silk scarf', N'S', N'Red', 2),
        (2, NULL,        N'Cash',          N'Kids tee',      N'6Y', N'Green', 3, NULL, NULL, NULL, NULL),
        (1, N'Youssef T.',N'Card',         N'Leather jacket',N'XL', N'Black', 1, N'Baseball cap', N'L', N'Black', 1),
        (1, NULL,        N'Mobile wallet', N'Slim jeans',    N'32', N'Blue',  1, NULL, NULL, NULL, NULL),
        (0, N'Sara A.',  N'Card',          N'Black hoodie',  N'L',  N'Black', 1, NULL, NULL, NULL, NULL),
        (0, NULL,        N'Cash',          N'Summer blouse', N'S',  N'Blue',  1, N'Kids tee', N'6Y', N'White', 1),
        (0, N'Omar K.',  N'Card',          N'Silk scarf',    N'S',  N'Red',   2, NULL, NULL, NULL, NULL);

    DECLARE @n INT = 1, @max INT = (SELECT COUNT(*) FROM @Orders), @sale INT;
    WHILE @n <= @max
    BEGIN
        INSERT INTO dbo.Sales (SaleDate, CustomerName, PaymentMethod, TotalAmount, UserID)
        SELECT DATEADD(MINUTE, 540 + @n * 17, CAST(CAST(DATEADD(DAY, -DayOff, GETDATE()) AS DATE) AS DATETIME)),
               Cust, Pay, 0, @u
        FROM @Orders WHERE N = @n;
        SET @sale = SCOPE_IDENTITY();

        INSERT INTO dbo.SaleItems (SaleID, InventoryID, Quantity, UnitPrice)
        SELECT @sale, i.InventoryID, o.Q1, p.Price
        FROM @Orders o
        JOIN dbo.Products  p ON p.Name = o.P1
        JOIN dbo.Sizes     s ON s.SizeName = o.S1
        JOIN dbo.Colors    c ON c.ColorName = o.C1
        JOIN dbo.Inventory i ON i.ProductID = p.ProductID AND i.SizeID = s.SizeID AND i.ColorID = c.ColorID
        WHERE o.N = @n;

        INSERT INTO dbo.SaleItems (SaleID, InventoryID, Quantity, UnitPrice)
        SELECT @sale, i.InventoryID, o.Q2, p.Price
        FROM @Orders o
        JOIN dbo.Products  p ON p.Name = o.P2
        JOIN dbo.Sizes     s ON s.SizeName = o.S2
        JOIN dbo.Colors    c ON c.ColorName = o.C2
        JOIN dbo.Inventory i ON i.ProductID = p.ProductID AND i.SizeID = s.SizeID AND i.ColorID = c.ColorID
        WHERE o.N = @n AND o.P2 IS NOT NULL;

        UPDATE dbo.Sales
        SET TotalAmount = (SELECT SUM(Quantity * UnitPrice) FROM dbo.SaleItems WHERE SaleID = @sale)
        WHERE SaleID = @sale;

        SET @n += 1;
    END
END
GO
