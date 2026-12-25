using System;

namespace Internal;

// Implemented by the generated container. Only the synchronous factory reads the build request.
public interface IGeneratedScope
{
    static abstract IContainer Create(in ScopeBuild request);
    void OnDisposed(Action callback);
}
