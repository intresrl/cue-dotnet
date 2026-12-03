using System.Runtime.CompilerServices;

namespace Cuelang.Cue.Tests;

public sealed class CueContextLifetimeTests
{
    [Fact]
    public void DisposingContextDisposesOutstandingValues()
    {
        var ctx = new CueContext();
        var top = ctx.Top();
        var compiled = ctx.Compile("{a: int, b: \"x\"}");
        var field = compiled.Lookup("a");
        var scalar = ctx.ToValue(42);
        var list = ctx.ToValue(scalar, ctx.ToValue(true));

        ctx.Dispose();

        foreach (var value in new[] { top, compiled, field, scalar, list })
        {
            Assert.Throws<ObjectDisposedException>(() => value.IncompleteKind());
        }
    }

    [Fact]
    public void DisposingContextDisposesManyValues()
    {
        var ctx = new CueContext();
        var values = Enumerable.Range(0, 1000).Select(i => ctx.ToValue(i)).ToArray();

        ctx.Dispose();

        Assert.All(values, value => Assert.Throws<ObjectDisposedException>(() => value.GetLong()));
    }

    [Fact]
    public void CreatingValuesAfterContextDisposalThrows()
    {
        var ctx = new CueContext();
        ctx.Dispose();

        Assert.Throws<ObjectDisposedException>(() => ctx.Top());
        Assert.Throws<ObjectDisposedException>(() => ctx.Bottom());
        Assert.Throws<ObjectDisposedException>(() => ctx.Compile("int"));
        Assert.Throws<ObjectDisposedException>(() => ctx.ToValue(1));
        Assert.Throws<ObjectDisposedException>(() => ctx.ToValue(true));
        Assert.Throws<ObjectDisposedException>(() => ctx.ToValue(0.5));
        Assert.Throws<ObjectDisposedException>(() => ctx.ToValue("hello"));
        Assert.Throws<ObjectDisposedException>(() => ctx.ToValue([1, 2, 3]));
        Assert.Throws<ObjectDisposedException>(() => ctx.ToValueAsUnsigned(1UL));
        Assert.Throws<ObjectDisposedException>(() => new Value(ctx, 1L));
    }

    [Fact]
    public void UsingValueAfterItsOwnDisposalThrows()
    {
        using var ctx = new CueContext();
        var value = ctx.ToValue(42);
        using var other = ctx.ToValue(1);

        value.Dispose();

        Assert.Throws<ObjectDisposedException>(() => value.GetLong());
        Assert.Throws<ObjectDisposedException>(() => other.Unify(value));
        Assert.Throws<ObjectDisposedException>(() => ctx.ToValue(other, value));
        Assert.Equal(1, other.GetLong());
    }

    [Fact]
    public void ValueDisposedBeforeContextIsSafe()
    {
        var ctx = new CueContext();
        var value = ctx.ToValue(42);

        value.Dispose();
        value.Dispose();
        ctx.Dispose();
        ctx.Dispose();

        Assert.Throws<ObjectDisposedException>(() => value.GetLong());
    }

    [Fact]
    public void ValueDisposedAfterContextIsSafe()
    {
        var ctx = new CueContext();
        var value = ctx.ToValue(42);

        ctx.Dispose();
        value.Dispose();
        value.Dispose();

        Assert.Throws<ObjectDisposedException>(() => value.GetLong());
    }

    [Fact]
    public void DisposingContextLeavesOtherContextsValuesUsable()
    {
        using var survivor = new CueContext();
        using var kept = survivor.ToValue("kept");

        var ctx = new CueContext();
        var dropped = ctx.ToValue("dropped");
        ctx.Dispose();

        Assert.Throws<ObjectDisposedException>(() => dropped.GetString());
        Assert.Equal("kept", kept.GetString());
    }

    [Fact]
    public void ContextDoesNotKeepAbandonedValuesAlive()
    {
        using var ctx = new CueContext();
        var abandoned = CreateAbandonedValue(ctx);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        Assert.False(abandoned.IsAlive);
    }

    [Fact]
    public void ConcurrentCreateAndDisposeThenContextDispose()
    {
        var ctx = new CueContext();
        var kept = new Value[64];

        Parallel.For(0, 512, i =>
        {
            var value = ctx.ToValue(i);
            if (i % 8 == 0)
            {
                kept[i / 8] = value;
            }
            else
            {
                value.Dispose();
            }
        });

        Assert.All(kept, (value, i) => Assert.Equal(i * 8, value.GetLong()));

        ctx.Dispose();

        Assert.All(kept, value => Assert.Throws<ObjectDisposedException>(() => value.GetLong()));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateAbandonedValue(CueContext ctx)
    {
        return new WeakReference(ctx.ToValue(42));
    }
}
