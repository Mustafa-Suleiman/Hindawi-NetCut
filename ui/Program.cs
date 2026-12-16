using System.Text;

namespace ArpShaper.UI;

internal static class Program
{
    private static readonly string ErrorLog =
        Path.Combine(AppContext.BaseDirectory, "hindawi-netcut-error.log");

    [STAThread]
    private static void Main()
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        Application.ThreadException += (_, e) => Report(e.Exception);

        try
        {
            Application.Run(new MainForm());
        }
        catch (Exception ex)
        {
            Report(ex);
        }
    }

    private static void Report(Exception exception)
    {
        try
        {
            var text = new StringBuilder()
                .AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}]")
                .AppendLine(exception.ToString())
                .AppendLine()
                .ToString();
            File.AppendAllText(ErrorLog, text);
        }
        catch
        {
            // Logging must never mask the original error.
        }

        MessageBox.Show(
            "An unexpected error occurred:\n\n" + exception.Message +
            "\n\nDetails were written to:\n" + ErrorLog,
            "Hindawi NetCut",
            MessageBoxButtons.OK,
            MessageBoxIcon.Error);
    }
}
