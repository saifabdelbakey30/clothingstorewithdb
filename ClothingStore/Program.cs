namespace ClothingStore
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            ApplicationConfiguration.Initialize();

            try
            {
                Db.EnsureDatabase();     // connect + create database/tables/sample data if missing
            }
            catch (Exception ex)
            {
                MessageBox.Show("The application could not connect to the database.\n\n" + ex.Message,
                    "Database connection", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            Application.Run(new frmLogin());
        }
    }
}
