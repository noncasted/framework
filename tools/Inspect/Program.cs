using Framework.Inspect.Commands;
using Framework.Inspect.Workspace;

namespace Framework.Inspect;

public static class Program
{
    public static int Main(string[] args)
    {
        return Run(args, Console.Out, Console.Error);
    }

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        CliOptions options;
        try
        {
            options = CliOptions.Parse(args);
        }
        catch (ArgumentException ex)
        {
            stderr.WriteLine(ex.Message);
            return 1;
        }

        var files = SolutionLoader.Load(options.RootPath, options.IncludeTests);

        switch (options.Command)
        {
            case "scopes":
                var generated = SolutionLoader.LoadGeneratedManifests(options.RootPath, options.IncludeTests);
                ScopesCommand.Execute(files, generated, options.Format, stdout);
                return 0;

            case "entities":
                EntitiesCommand.Execute(files, options.Format, stdout);
                return 0;

            case "states":
                StatesCommand.Execute(files, options.Format, stdout);
                return 0;

            case "network":
                NetworkCommand.Execute(files, options.Format, stdout);
                return 0;

            case "deps":
                DepsCommand.Execute(files, options.RootPath, options.FeatureRoot, options.Format, stdout);
                return 0;

            case "symbols":
                SymbolsCommand.Execute(files, options.Query, options.Kind, options.Audit, options.Format, stdout);
                return 0;

            default:
                stderr.WriteLine($"Unknown command '{options.Command}'. {CliOptions.Usage}");
                return 1;
        }
    }
}
