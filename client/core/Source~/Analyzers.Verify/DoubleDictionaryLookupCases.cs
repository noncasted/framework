using System;

namespace Framework.Analyzers.Verify;

// FWR015: ContainsKey(key) followed by dict[key] read inside the guarded branch.
internal static class DoubleDictionaryLookupCases
{
    public static void Run(Harness harness)
    {
        harness.Case("FWR015 Dictionary, IDictionary, IReadOnlyDictionary, ConcurrentDictionary, and && chains reported", One("""
            using System.Collections.Concurrent;
            using System.Collections.Generic;
            public class Sample
            {
                public int Run(
                    Dictionary<string, int> dict,
                    IDictionary<string, int> idict,
                    IReadOnlyDictionary<string, int> rodict,
                    ConcurrentDictionary<string, int> cdict,
                    string key,
                    bool ready)
                {
                    var sum = 0;
                    if (dict.ContainsKey(key))
                        sum += dict[key];

                    if (ready && idict.ContainsKey(key))
                    {
                        sum += idict[key];
                    }

                    if (rodict.ContainsKey(key) == true)
                        sum += rodict[key];

                    if (cdict.ContainsKey(key))
                        sum += cdict[key];

                    return sum;
                }
            }
            """), new[] { "FWR015@14", "FWR015@17", "FWR015@22", "FWR015@25" });

        harness.Case("FWR015 write-only assignment, different key, different dict, TryGetValue, and || are clean", One("""
            using System.Collections.Generic;
            public class Sample
            {
                public int Run(Dictionary<string, int> a, Dictionary<string, int> b, string k1, string k2, bool flag)
                {
                    if (a.ContainsKey(k1))
                        a[k1] = 42;

                    if (a.ContainsKey(k1))
                        return a[k2];

                    if (a.ContainsKey(k1))
                        return b[k1];

                    if (flag || a.ContainsKey(k1))
                        return a[k1];

                    if (a.TryGetValue(k1, out var val))
                        return val;

                    return 0;
                }
            }
            """), Array.Empty<string>());

        harness.Case("FWR015 third-party code is skipped", new[]
        {
            new Source("Assets/Plugins/Vendor.cs", """
                using System.Collections.Generic;
                public class Vendor
                {
                    public int Get(Dictionary<string, int> d, string k)
                    {
                        if (d.ContainsKey(k)) return d[k];
                        return 0;
                    }
                }
                """)
        }, Array.Empty<string>());
    }

    private static Source[] One(string text)
    {
        return new[] { new Source("Runtime/Sample.cs", text) };
    }
}
