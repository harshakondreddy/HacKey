// Creates a second, virtual display (private CoreGraphics API) and keeps it until killed. CI only.
#import <Foundation/Foundation.h>
#import <CoreGraphics/CoreGraphics.h>
@interface CGVirtualDisplayMode : NSObject
- (instancetype)initWithWidth:(uint32_t)w height:(uint32_t)h refreshRate:(double)r;
@end
@interface CGVirtualDisplaySettings : NSObject
@property(nonatomic) uint32_t hiDPI;
@property(nonatomic, strong) NSArray *modes;
@end
@interface CGVirtualDisplayDescriptor : NSObject
@property(nonatomic, strong) NSString *name;
@property(nonatomic) uint32_t maxPixelsWide, maxPixelsHigh, productID, vendorID, serialNum;
@property(nonatomic) CGSize sizeInMillimeters;
@property(nonatomic, strong) dispatch_queue_t queue;
@end
@interface CGVirtualDisplay : NSObject
@property(nonatomic, readonly) CGDirectDisplayID displayID;
- (instancetype)initWithDescriptor:(CGVirtualDisplayDescriptor *)d;
- (BOOL)applySettings:(CGVirtualDisplaySettings *)s;
@end
int main(void) {
    @autoreleasepool {
        CGVirtualDisplayDescriptor *d = [NSClassFromString(@"CGVirtualDisplayDescriptor") new];
        d.name = @"probe"; d.maxPixelsWide = 1280; d.maxPixelsHigh = 800;
        d.sizeInMillimeters = CGSizeMake(300, 190);
        d.productID = 1; d.vendorID = 2; d.serialNum = 3;
        d.queue = dispatch_get_main_queue();
        CGVirtualDisplay *v = [[NSClassFromString(@"CGVirtualDisplay") alloc] initWithDescriptor:d];
        CGVirtualDisplaySettings *s = [NSClassFromString(@"CGVirtualDisplaySettings") new];
        s.modes = @[[[NSClassFromString(@"CGVirtualDisplayMode") alloc] initWithWidth:1280 height:800 refreshRate:60]];
        if (!v || ![v applySettings:s]) { fprintf(stderr, "no virtual display\n"); return 1; }
        sleep(2);
        // Left of the main display and lower: negative coordinates, the awkward case.
        CGDisplayConfigRef c;
        CGBeginDisplayConfiguration(&c);
        CGConfigureDisplayOrigin(c, v.displayID, -1280, 200);
        CGCompleteDisplayConfiguration(c, kCGConfigureForSession);
        printf("virtual display %u ready\n", v.displayID);
        fflush(stdout);
        [[NSRunLoop mainRunLoop] run];
    }
}
