#include "RingBuffer.h"

void RingBuffer::Put(const BYTE* from, SIZE_T length)
{
    if (!length || length % 4) return;
    if (length > capacity) {
        from += length - capacity;
        length = capacity;
    }
    KIRQL previous;
    KeAcquireSpinLock(&lock, &previous);
    const SIZE_T tail = (head + used) % capacity;
    const SIZE_T first = min(length, capacity - tail);
    RtlCopyMemory(bytes + tail, from, first);
    if (length > first) RtlCopyMemory(bytes, from + first, length - first);
    used += length;
    if (used > capacity) {
        head = (head + used - capacity) % capacity;
        used = capacity;
    }
    KeReleaseSpinLock(&lock, previous);
}

void RingBuffer::Take(BYTE* dest, SIZE_T length, SIZE_T* taken)
{
    KIRQL previous;
    KeAcquireSpinLock(&lock, &previous);
    length = min(length, used);
    length -= length % 4;
    const SIZE_T first = min(length, capacity - head);
    if (first) RtlCopyMemory(dest, bytes + head, first);
    if (length > first) RtlCopyMemory(dest + first, bytes, length - first);
    used -= length;
    head = (head + length) % capacity;
    KeReleaseSpinLock(&lock, previous);
    *taken = length;
}

void RingBuffer::Clear()
{
    KIRQL previous;
    KeAcquireSpinLock(&lock, &previous);
    head = used = 0;
    KeReleaseSpinLock(&lock, previous);
}
