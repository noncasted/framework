using System;
using MemoryPack;

namespace Shared;

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field)]
public sealed class ZeroPaddedNullableLongAttribute :
    MemoryPackCustomFormatterAttribute<ZeroPaddedNullableLongFormatter, long?>
{
    public override ZeroPaddedNullableLongFormatter GetFormatter() => new();
}
