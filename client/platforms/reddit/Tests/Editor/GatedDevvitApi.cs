using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Internal;

namespace Global.Publisher.Reddit.Tests
{
    // A server whose first POST waits for the test (OpenFirst); the GETs and the later POSTs go to the inner server at
    // once. The bodies of the POSTs are written down.
    public class GatedDevvitApi : IDevvitApi
    {
        public GatedDevvitApi(IDevvitApi inner)
        {
            _inner = inner;
        }

        private readonly IDevvitApi _inner;
        private readonly UniTaskCompletionSource<string> _first = new();
        private readonly List<string> _posts = new();

        public IReadOnlyList<string> Posts => _posts;

        public void OpenFirst()
        {
            _first.TrySetResult("{\"ok\":true}");
        }

        public UniTask<string> Get(IReadOnlyLifetime lifetime, string path)
        {
            return _inner.Get(lifetime, path);
        }

        public UniTask<string> Post(IReadOnlyLifetime lifetime, string path, string json)
        {
            _posts.Add(json);

            if (_posts.Count == 1)
                return _first.Task;

            return _inner.Post(lifetime, path, json);
        }
    }
}
