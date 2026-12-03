using System.Runtime.CompilerServices;

namespace Cuelang.Cue;

public sealed unsafe class CueContext : IDisposable
{
    private static readonly object Tracked = new();

    private readonly CueResource _resource = new(NativeMethods.cue_newctx());

    // Weak so that values the caller dropped without disposing can still be collected and finalized.
    private readonly ConditionalWeakTable<Value, object> _values = new();
    private readonly Lock _lock = new();
    private volatile bool _disposed;

    internal nuint Handle
    {
        get
        {
            ThrowIfDisposed();
            return _resource.Handle;
        }
    }

    public Value Top()
    {
        ThrowIfDisposed();
        return new Value(this, NativeMethods.cue_top(Handle));
    }

    public Value Bottom()
    {
        ThrowIfDisposed();
        return new Value(this, NativeMethods.cue_bottom(Handle));
    }

    public Value Compile(string value, params BuildOption[] options)
    {
        ThrowIfDisposed();

        using var source = NativeUtf8String.From(value);
        using var encoded = EncodedBuildOptions.From(options);
        
        nuint result = 0;
        var err = NativeMethods.cue_compile_string(Handle, source.Str, encoded.Options, &result);
        ThrowIfError(err);
        return new Value(this, result);
    }

    public Value Compile(byte[] value, params BuildOption[] options)
    {
        ThrowIfDisposed();

        using var encoded = EncodedBuildOptions.From(options);

        fixed (byte* source = value)
        {
            nuint result = 0;
            var err = NativeMethods.cue_compile_bytes(Handle, source, (nuint)value.Length, encoded.Options, &result);
            ThrowIfError(err);
            return new Value(this, result);
        }
    }

    public Value ToValue(long value) => new(this, value);

    public Value ToValueAsUnsigned(ulong value)
    {
        ThrowIfDisposed();
        return new Value(this, NativeMethods.cue_from_uint64(Handle, value));
    }

    public Value ToValue(bool value) => new(this, value);

    public Value ToValue(double value) => new(this, value);

    public Value ToValue(string value) => new(this, value);

    public Value ToValue(byte[] value) => new(this, value);

    public Value ToValue(params Value[] values)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(values);

        if (values.Length == 0)
        {
            return new Value(this, NativeMethods.cue_from_list(Handle, null, 0));
        }

        var handles = new nuint[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            var value = values[i] ?? throw new ArgumentException("Values cannot contain null entries.", nameof(values));
            if (!ReferenceEquals(value.Context, this))
            {
                throw new ArgumentException("All values must belong to this context.", nameof(values));
            }

            handles[i] = value.Handle;
        }

        fixed (nuint* ptr = handles)
        {
            return new Value(this, NativeMethods.cue_from_list(Handle, ptr, (nuint)handles.Length));
        }
    }

    public void Dispose()
    {
        Value[] outstanding;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            outstanding = _values.Select(entry => entry.Key).ToArray();
            _values.Clear();
        }

        foreach (var value in outstanding)
        {
            value.Dispose();
        }

        _resource.Dispose();
    }

    internal void Track(Value value)
    {
        lock (_lock)
        {
            if (!_disposed)
            {
                _values.AddOrUpdate(value, Tracked);
                return;
            }
        }

        // The context was disposed while the value was being created: release it instead of leaking it.
        value.Dispose();
        ThrowIfDisposed();
    }

    internal void Untrack(Value value)
    {
        lock (_lock)
        {
            _values.Remove(value);
        }
    }

    internal void ThrowIfError(nuint error)
    {
        if (error != 0)
        {
            throw new CueError(this, error);
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}

