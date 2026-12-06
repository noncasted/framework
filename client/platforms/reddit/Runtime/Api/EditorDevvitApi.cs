using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.Reddit
{
    // The Devvit server of the editor and the tests: a table of routes (a method and a path -> the answer to a body). A
    // route refuses by throwing DevvitApiException (Refusal); a path without a route answers 404. The answers come at
    // once, the calls are written down in their order ("POST /api/...").
    public class EditorDevvitApi : IDevvitApi
    {
        private const string GetMethod = "GET";
        private const string PostMethod = "POST";

        private readonly Dictionary<string, Func<string, string>> _routes = new();
        private readonly List<string> _calls = new();

        public IReadOnlyList<string> Calls => _calls;

        // answer gets the body of a POST, null for a GET. A route set twice is replaced.
        public void Route(string method, string path, Func<string, string> answer)
        {
            if (method != GetMethod && method != PostMethod)
                throw new ArgumentOutOfRangeException(nameof(method), method, "[EditorDevvitApi] GET or POST");

            _routes[KeyOf(method, path)] = answer;
        }

        // A refusal written as the Devvit server writes it: { "error": ... }.
        public static DevvitApiException Refusal(string path, int status, string error)
        {
            return new DevvitApiException(path, status, $"{{\"error\":\"{error}\"}}");
        }

        public UniTask<string> Get(IReadOnlyLifetime lifetime, string path)
        {
            return Send(lifetime, GetMethod, path, null);
        }

        public UniTask<string> Post(IReadOnlyLifetime lifetime, string path, string json)
        {
            return Send(lifetime, PostMethod, path, json);
        }

        private UniTask<string> Send(IReadOnlyLifetime lifetime, string method, string path, string body)
        {
            var key = KeyOf(method, path);
            _calls.Add(key);

            if (lifetime.IsTerminated == true)
                return UniTask.FromCanceled<string>();

            if (_routes.TryGetValue(key, out var answer) == false)
                return UniTask.FromException<string>(Refusal(path, 404, $"no route {key} in the editor"));

            // A refusal of a route reaches the caller through the task, as a refusal of the page does.
            try
            {
                return UniTask.FromResult(answer(body));
            }
            catch (DevvitApiException exception)
            {
                return UniTask.FromException<string>(exception);
            }
        }

        private static string KeyOf(string method, string path)
        {
            return method + " " + path;
        }
    }
}
