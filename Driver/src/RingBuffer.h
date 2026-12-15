#pragma once
#ifndef MIKE_TEST
#include "Globals.h"
#endif

// PCM16 stereo, 48 kHz. Keep only the most recent 40 ms on overflow.
// All state including the lock lives in the nonpaged adapter allocation.
class RingBuffer final {
    static constexpr SIZE_T capacity = 7680;
    KSPIN_LOCK lock;
    BYTE bytes[capacity];
    SIZE_T head = 0, used = 0;
public:
    RingBuffer() { KeInitializeSpinLock(&lock); }
    void Put(const BYTE* from, SIZE_T length);
    void Take(BYTE* dest, SIZE_T length, SIZE_T* taken);
    void Clear();
};
