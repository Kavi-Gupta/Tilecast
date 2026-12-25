using System.Runtime.InteropServices;

namespace Io.Nekohasekai.ScreenSharing.Session;

// A full-colour 4K picture takes 25 to 50 MB. Windows hands out fresh memory of that size zeroed and
// page by page, which costs more than copying the picture, so finished buffers are used again.
internal sealed unsafe class SoftwareFramePool : IDisposable
{
    private const int MaxSpares = 16;
    private const int Alignment = 64;

    private readonly Lock _lock = new();
    private readonly Stack<nint> _spares = new();
    private int _size;
    private bool _disposed;

    public nint Rent(int size)
    {
        lock (_lock)
        {
            if (size != _size)
            {
                FreeSparesLocked();
                _size = size;
            }
            if (_spares.TryPop(out nint spare))
            {
                return spare;
            }
        }
        return (nint)NativeMemory.AlignedAlloc((nuint)size, Alignment);
    }

    public void Return(nint buffer, int size)
    {
        lock (_lock)
        {
            if (!_disposed && size == _size && _spares.Count < MaxSpares)
            {
                _spares.Push(buffer);
                return;
            }
        }
        NativeMemory.AlignedFree((void*)buffer);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            FreeSparesLocked();
        }
    }

    private void FreeSparesLocked()
    {
        while (_spares.TryPop(out nint spare))
        {
            NativeMemory.AlignedFree((void*)spare);
        }
    }
}
