using WpfApp1;
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // This asInvoker probe can only enter the no-injection candidate startup branch.
        // The normal application's administrator manifest remains intact.
        if (args.Length != 3 || args[0] != "--update-health") return 2;
        var app = new App(); app.InitializeComponent(); return app.Run();
    }
}
