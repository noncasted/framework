using UnityEditor;

namespace Internal;

// A project step around the player builds of the framework platforms (Internal.WebGlBuild of
// platforms/web): prepares content before the build and cleans it up after. Every non-abstract class implementing it is picked up by
// PlayerBuildSteps; it needs a parameterless constructor (the contract of Unity's
// IPreprocessBuildWithReport). The step decides by the target what it does.
// Unity's build callbacks do not cover this: IPostprocessBuildWithReport is skipped when the build
// fails, so content added for the build would stay in the project. AfterBuild is called for
// every step whose BeforeBuild was called - also when it threw, a later step threw or the
// build failed - and before the batchmode exit.
public interface IPlayerBuildStep
{
    void BeforeBuild(BuildTarget target);

    // succeeded is false when the build failed or did not start (a step or the build setup threw).
    void AfterBuild(BuildTarget target, bool succeeded);
}
