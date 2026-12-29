using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using UnityEditor;
using UnityEditor.Build.Reporting;

namespace Internal;

// Runs the project IPlayerBuildSteps around a player build: IPlayerBuildStep.BeforeBuild
// in the order of the full type names, then the build, then IPlayerBuildStep.AfterBuild in reverse
// order. Not tied to a platform: the build entry point of a platform (Internal.WebGlBuild) wraps its whole
// build in Run and turns a failure into the batchmode exit code.
public static class PlayerBuildSteps
{
    private static readonly ILog _log = Logs.Of(typeof(PlayerBuildSteps));

    // Multiple failures are reported together in an AggregateException.
    // An exception of the build or of a step is rethrown only after every started step got its
    // IPlayerBuildStep.AfterBuild.
    public static BuildReport Run(BuildTarget target, Func<BuildReport> build)
    {
        var steps = Find();
        var started = new List<IPlayerBuildStep>(steps.Count);
        var errors = new List<Exception>();
        BuildReport report = null;

        if (steps.Count > 0)
            _log.Info("{Target}: {Steps}", target, string.Join(", ", steps.Select(step => step.GetType().FullName)));

        try
        {
            foreach (var step in steps)
            {
                // Added before the call: a step that throws halfway still cleans up what it left.
                started.Add(step);
                step.BeforeBuild(target);
            }

            report = build();
        }
        catch (Exception exception)
        {
            // Rethrown below, after the cleanup.
            errors.Add(exception);
        }

        var succeeded = report != null && report.summary.result == BuildResult.Succeeded;

        for (var i = started.Count - 1; i >= 0; i--)
        {
            try
            {
                started[i].AfterBuild(target, succeeded);
            }
            catch (Exception exception)
            {
                // One failed cleanup must not skip the others; rethrown below.
                errors.Add(exception);
            }
        }

        if (errors.Count == 1)
            ExceptionDispatchInfo.Capture(errors[0]).Throw();

        if (errors.Count > 1)
            throw new AggregateException($"[PlayerBuildSteps] {target} build: {errors.Count} errors", errors);

        return report;
    }

    internal static IReadOnlyList<IPlayerBuildStep> Find()
    {
        // An open generic step is a base of closed steps of a project and cannot be created itself.
        return TypeCache.GetTypesDerivedFrom<IPlayerBuildStep>()
                        .Where(type => type.IsAbstract == false && type.ContainsGenericParameters == false)
                        .OrderBy(type => type.FullName, StringComparer.Ordinal)
                        .Select(type => (IPlayerBuildStep)Activator.CreateInstance(type))
                        .ToArray();
    }
}
