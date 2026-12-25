namespace PanguEngine.App;

internal static class Program
{
    private static void Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("PANGU_LOAD_PROJECT_MODS") == "1")
        {
            var modListPath = Path.Combine(AppContext.BaseDirectory, "project-mods.txt");
            var modArgs = new List<string>();
            foreach (var path in File.ReadLines(modListPath))
            {
                modArgs.Add("--mod");
                modArgs.Add(path);
            }

            args = [.. modArgs, .. args];
        }

        Bootstrap.Launch(args);
    }
}