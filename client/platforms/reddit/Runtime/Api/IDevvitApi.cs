using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.Reddit
{
    // The Devvit server of the page: the only way out of the web view (CSP connect-src 'self'). WebDevvitApi in a WebGL
    // player, EditorDevvitApi (a table of routes) in the editor and the tests.
    public interface IDevvitApi
    {
        // A GET of a path of the server (/api/...). The answers as of Post.
        UniTask<string> Get(IReadOnlyLifetime lifetime, string path);

        // A POST of a JSON text to a path of the server (/api/...). The text of a 2xx answer; DevvitApiException for no
        // answer or another status; OperationCanceledException when the lifetime ends first. Nothing is repeated.
        UniTask<string> Post(IReadOnlyLifetime lifetime, string path, string json);
    }
}
