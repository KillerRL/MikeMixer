#define MIKE_TEST
#include <algorithm>
#include <cassert>
#include <cstdio>
#include <cstring>
#include <deque>
#include <mutex>
#include <random>
using SIZE_T=size_t;
using BYTE=unsigned char;
using KSPIN_LOCK=std::mutex;
using KIRQL=int;
using std::min;
void KeInitializeSpinLock(KSPIN_LOCK*) {}
void KeAcquireSpinLock(KSPIN_LOCK* l,KIRQL* old){*old=0;l->lock();}
void KeReleaseSpinLock(KSPIN_LOCK* l,KIRQL){l->unlock();}
#define RtlCopyMemory memcpy
#include "src/RingBuffer.cpp"

int main(){
    RingBuffer fifo[4];
    std::deque<unsigned> expected[4];
    std::mt19937 gen(123);
    unsigned frames[2400];
    for (unsigned i=0;i<20000;i++){
        unsigned id=gen()%4, count=gen()%2400;
        auto& q=expected[id];
        if (i%101==0){fifo[id].Clear();q.clear();}
        else if(gen()%2){
            for(unsigned j=0;j<count;j++){
                frames[j]=(gen()>>2)|(id<<30);
                q.push_back(frames[j]);
                if(q.size()>1920)q.pop_front();
            }
            fifo[id].Put((BYTE*)frames,count*4);
        }else{
            SIZE_T actual=0;
            fifo[id].Take((BYTE*)frames,count*4,&actual);
            assert(actual==4*min(q.size(),SIZE_T(count)));
            for(unsigned j=0;j<actual/4;j++){
                assert(frames[j]==q.front());
                q.pop_front();
            }
        }
    }
    puts("PASS: 4 isolated cables, 20000 operations including wrap, clear and overflow");
}
