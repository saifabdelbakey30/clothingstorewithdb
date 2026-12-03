using System.Data;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;

namespace ClothingStore
{
    /// <summary>
    /// Central place for database connectivity (ADO.NET / Microsoft.Data.SqlClient).
    /// - Finds a SQL Server instance (LocalDB, SQL Express, ...).
    /// - Creates the database + tables + sample data on first run (Database/ClothingStore.sql).
    /// - Gives every screen a ready connection string and friendly SqlException messages.
    /// </summary>
    internal static class Db
    {
        public const string DatabaseName = "UrbanWearDB";

        // Servers tried in order. Set the environment variable URBANWEAR_SERVER to force one,
        // or URBANWEAR_CONN to supply a complete connection string for the database.
        private static readonly string[] CandidateServers =
        {
            @"(localdb)\MSSQLLocalDB",
            @".\SQLEXPRESS",
            @"localhost",
            @"(localdb)\ProjectModels",
            @"(localdb)\v11.0"
        };

        /// <summary>Connection string of the application database (valid after EnsureDatabase()).</summary>
        public static string ConnectionString { get; private set; }

        // ------------------------------------------------------------------
        // Start-up: connect, create the database if needed
        // ------------------------------------------------------------------
        public static void EnsureDatabase()
        {
            string full = Environment.GetEnvironmentVariable("URBANWEAR_CONN");
            if (!string.IsNullOrWhiteSpace(full))
            {
                ConnectionString = full;
                using (var con = new SqlConnection(ConnectionString)) con.Open();   // just verify
                return;
            }

            string forced = Environment.GetEnvironmentVariable("URBANWEAR_SERVER");
            string[] servers = string.IsNullOrWhiteSpace(forced) ? CandidateServers : new[] { forced };

            SqlException last = null;
            foreach (string server in servers)
            {
                string master = BuildConnectionString(server, "master");
                try
                {
                    using (var con = new SqlConnection(master))
                    {
                        con.Open();
                        if (!DatabaseReady(con))
                            RunSetupScript(con);
                    }
                    ConnectionString = BuildConnectionString(server, DatabaseName);
                    return;
                }
                catch (SqlException ex)
                {
                    last = ex;      // try the next server
                }
            }

            throw new InvalidOperationException(
                "Could not connect to SQL Server (tried: " + string.Join(", ", servers) + ").\n\n" +
                "Install SQL Server LocalDB / SQL Express, or set the environment variable " +
                "URBANWEAR_SERVER to your server name.\n\nLast error: " + (last == null ? "n/a" : last.Message), last);
        }

        private static string BuildConnectionString(string server, string database)
        {
            return new SqlConnectionStringBuilder
            {
                DataSource = server,
                InitialCatalog = database,
                IntegratedSecurity = true,
                TrustServerCertificate = true,
                Encrypt = SqlConnectionEncryptOption.Optional,
                ConnectTimeout = 5
            }.ConnectionString;
        }

        /// <summary>True when the database and its last-created table already exist.</summary>
        private static bool DatabaseReady(SqlConnection masterCon)
        {
            using (var cmd = new SqlCommand("SELECT DB_ID(@name)", masterCon))
            {
                cmd.Parameters.Add("@name", SqlDbType.NVarChar, 128).Value = DatabaseName;
                object id = cmd.ExecuteScalar();
                if (id == null || id == DBNull.Value) return false;
            }
            // check that our tables exist inside the database
            using (var cmd = new SqlCommand("SELECT OBJECT_ID(@obj, N'U')", masterCon))
            {
                cmd.Parameters.Add("@obj", SqlDbType.NVarChar, 256).Value = "[" + DatabaseName + "].[dbo].[SaleItems]";
                object o = cmd.ExecuteScalar();
                return o != null && o != DBNull.Value;
            }
        }

        /// <summary>Runs the embedded Database/ClothingStore.sql (batches separated by GO).</summary>
        private static void RunSetupScript(SqlConnection con)
        {
            string script = ReadEmbeddedScript();
            var batch = new StringBuilder();
            foreach (string rawLine in script.Split('\n'))
            {
                string line = rawLine.TrimEnd('\r');
                if (line.Trim().Equals("GO", StringComparison.OrdinalIgnoreCase))
                {
                    ExecuteBatch(con, batch.ToString());
                    batch.Clear();
                }
                else
                {
                    batch.AppendLine(line);
                }
            }
            ExecuteBatch(con, batch.ToString());
        }

        private static void ExecuteBatch(SqlConnection con, string sql)
        {
            if (string.IsNullOrWhiteSpace(sql)) return;
            using (var cmd = new SqlCommand(sql, con) { CommandTimeout = 120 })
                cmd.ExecuteNonQuery();
        }

        private static string ReadEmbeddedScript()
        {
            var asm = typeof(Db).Assembly;
            string name = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("ClothingStore.sql", StringComparison.OrdinalIgnoreCase));
            if (name == null)
                throw new FileNotFoundException("The embedded SQL script (ClothingStore.sql) was not found.");
            using (var stream = asm.GetManifestResourceStream(name))
            using (var reader = new StreamReader(stream, Encoding.UTF8))
                return reader.ReadToEnd();
        }

        // ------------------------------------------------------------------
        // Small helpers used by the screens
        // ------------------------------------------------------------------
        /// <summary>Creates and opens a new connection. Callers must wrap it in a using block.</summary>
        public static SqlConnection OpenConnection()
        {
            var con = new SqlConnection(ConnectionString);
            con.Open();
            return con;
        }

        /// <summary>Opens a connection; on failure shows a message and returns null.</summary>
        public static SqlConnection OpenConnectionOrNull()
        {
            try { return OpenConnection(); }
            catch (SqlException ex)
            {
                ShowError("Connecting to the database", ex);
                return null;
            }
        }

        /// <summary>Disconnected read: SqlDataAdapter.Fill into a DataTable.</summary>
        public static DataTable GetTable(string sql, params SqlParameter[] parameters)
        {
            var table = new DataTable();
            using (var con = new SqlConnection(ConnectionString))
            using (var cmd = new SqlCommand(sql, con))
            using (var adapter = new SqlDataAdapter(cmd))
            {
                if (parameters != null && parameters.Length > 0) cmd.Parameters.AddRange(parameters);
                adapter.Fill(table);      // Fill opens and closes the connection by itself
            }
            return table;
        }

        public static string HashPassword(string password)
        {
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(password ?? "")));
        }

        // ------------------------------------------------------------------
        // Error handling
        // ------------------------------------------------------------------
        /// <summary>Turns a SqlException into a message a user can understand.</summary>
        public static string Describe(SqlException ex)
        {
            switch (ex.Number)
            {
                case 2627:
                case 2601: return "This record already exists (duplicate value in a unique field).";
                case 547: return "This operation conflicts with related data (a foreign-key or CHECK constraint). " +
                                 "For example, the record may be used by other records, or a value is out of range.";
                case 515: return "A required value is missing (NULL is not allowed).";
                case 8152:
                case 2628: return "One of the values is too long for its database column.";
                case 245:
                case 8114:
                case 8115: return "One of the values has an invalid format for its database column.";
                case 208: return "A required database table is missing. Run Database/ClothingStore.sql to create it.";
                case 4060: return "The database could not be opened. Make sure it was created (Database/ClothingStore.sql).";
                case 1205: return "The database was busy (deadlock). Please try again.";
                case -2: return "The database operation timed out. Please try again.";
                case -1:
                case 2:
                case 53:
                case 18456: return "Cannot connect to the database server. Check that SQL Server is running.";
                default: return "Database error: " + ex.Message;
            }
        }

        public static void ShowError(string action, SqlException ex)
        {
            MessageBox.Show(action + " failed.\n\n" + Describe(ex), "Database error",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
