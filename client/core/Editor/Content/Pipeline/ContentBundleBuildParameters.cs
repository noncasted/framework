using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Build.Pipeline;
using UnityEngine;

namespace Internal
{
    // The compression of each bundle file: LZ4 by chunks, except the preloaded bundles of WebGL, which are written
    // uncompressed. Those ride in the .data file, which Unity compresses whole (brotli or gzip of the player settings):
    // brotli of an LZ4 file gains almost nothing, brotli of the raw file is about an eighth smaller (neon-dodge 2026-12-02:
    // 421 KB -> 368 KB of the served .data). The price is the memory of the page: the .data holds the raw bytes.
    public sealed class ContentBundleBuildParameters : BundleBuildParameters
    {
        private readonly HashSet<string> _uncompressed;

        public ContentBundleBuildParameters(BuildTarget target, BuildTargetGroup group, string output, IEnumerable<string> uncompressed)
            : base(target, group, output)
        {
            BundleCompression = BuildCompression.LZ4;
            _uncompressed = new HashSet<string>(uncompressed);
        }

        public override BuildCompression GetCompressionForIdentifier(string identifier)
        {
            return _uncompressed.Contains(identifier) ? BuildCompression.Uncompressed : base.GetCompressionForIdentifier(identifier);
        }
    }
}
