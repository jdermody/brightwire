using System;
using System.Threading;
using BrightData.Cuda.CudaToolkit.Types;

namespace BrightData.Cuda.Helper
{
    /// <summary>
    /// A pointer to a block of device memory (the block is owned by another pointer)
    /// </summary>
    internal class PtrToMemory(IDeviceMemoryPtr rootBlock, CuDevicePtr ptr, SizeT size) : IDeviceMemoryPtr
    {
        readonly CudaDeviceVariable<float> _ptr = new(ptr, false, size);

        // Number of references this view has acquired from the root block through AddRef
        // that have not yet been released. Tracked so that Dispose can clean up the
        // references the view itself acquired, without affecting references held by callers.
        int _heldReferences;

        public void Dispose()
        {
            // Release only the references this view acquired through AddRef (callers that
            // manually Release() every AddRef() leave the held count at zero, making this
            // a no-op).
            var held = Interlocked.Exchange(ref _heldReferences, 0);
            for (var i = 0; i < held; i++)
                rootBlock.Release();
        }

        public CudaDeviceVariable<float> DeviceVariable => _ptr;
        public CuDevicePtr DevicePointer => _ptr.DevicePointer;
        public uint Size => _ptr.Size;

        public void CopyToHost(ArraySegment<float> target)
        {
            if (target.Count <= 0 || target.Offset >= Size)
                return;
            var offsetInBytes = target.Offset * sizeof(float);
            var countInBytes = Math.Min(Size, (uint)target.Count) * sizeof(float);
            // Device source starts at this view's origin (0); only the host
            // destination is shifted by the segment offset.
            _ptr.CopyToHost(target.Array!, 0, offsetInBytes, countInBytes);
        }

        public void Clear()
        {
            _ptr.Memset(0);
        }

        public IDeviceMemoryPtr Offset(uint offsetInFloats, uint size)
        {
            var offsetPtr = _ptr.DevicePointer.Pointer + (offsetInFloats * sizeof(float));
            return new PtrToMemory(rootBlock, new CuDevicePtr(offsetPtr), size * sizeof(float));
        }

        public void CopyToDevice(float[] source)
        {
	        _ptr.CopyToDevice(source);
        }

        public void CopyToDevice(IDeviceMemoryPtr source)
        {
	        _ptr.CopyToDevice(source.DeviceVariable);
        }
        public unsafe void CopyToDevice(ReadOnlySpan<float> span, uint targetOffset)
        {
            fixed (float* p = span)                                                                             
            {
                if (targetOffset >= Size || span.IsEmpty)
                    return;
                var count = Math.Min(Size - targetOffset, (uint)span.Length);
                DeviceVariable.CopyToDevice((IntPtr)p, 0, targetOffset * sizeof(float), count * sizeof(float));
            }
        }

        public unsafe void CopyToDevice(float* ptr, uint sourceOffset, uint targetOffset, uint size)
        {
            DeviceVariable.CopyToDevice((IntPtr)ptr, sourceOffset, targetOffset, (int)size * sizeof(float));
        }

        public void CopyToHost(float[] target)
        {
            _ptr.CopyToHost(target);
        }

	    public int AddRef()
        {
            Interlocked.Increment(ref _heldReferences);
		    return rootBlock.AddRef();
	    }

	    public int Release()
        {
            Interlocked.Decrement(ref _heldReferences);
	        return rootBlock.Release();
        }

        public bool IsValid => rootBlock.IsValid;
    }
}
