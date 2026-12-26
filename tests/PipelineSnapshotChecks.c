// Build with the Android NDK using the same includes and libs as libvulkan.so.
#include "../host/vulkan/vulkan_interpose.c"
#include <assert.h>
int main(void) {
    assert(!pc_snapshot_due(0,3999,1000,0));
    assert(pc_snapshot_due(0,4000,1000,0));
    assert(!pc_snapshot_due(0,18999,5000,4000));
    assert(pc_snapshot_due(0,19000,5000,4000));
    assert(!pc_snapshot_due(0,19000,18000,4000));
    assert(pc_snapshot_due(1,19000,18000,18000));
    assert(pc_snapshot_due(1,0,123,123));
    unsigned old=0, current=0;
    uint64_t last=0, dirty=0;
    for (uint64_t t=1000; t<61000; t+=10) {
        if ((t-1000)%4000==0) dirty=t;
        if (t-dirty==3000) old++;
        if (dirty>last && pc_snapshot_due(0,t,dirty,last)) {current++;last=t;}
    }
    printf("PASS first, throttle, debounce, force; simulated 60s old=%u new=%u\n",old,current);
    assert(old==15 && current==4);
    return 0;
}
