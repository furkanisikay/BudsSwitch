// macOS's Bluetooth for MacBluetooth.cs. IOBluetooth is an Objective-C framework that calls back on the
// main run loop; this file puts what the program needs of it behind a few C functions, so that the C#
// side stays a list of declarations. Built by BudsSwitch.Portable.csproj with the system's clang.
//
// The order of the calls that open a channel, and the two things IOBluetooth gets wrong (a filtered SDP
// query that silently fails, an "open" that reports an error although the channel is open), come from
// BudsSwitchMac by onurakbas, which has run them against real earbuds; see Acknowledgements in README.md.
// Nothing here has met real earbuds itself.
//
// Threads: IOBluetooth is used on the main thread only. A function called from another thread hands its
// work to the main queue; only bs_open, bs_receive and bs_wait block their caller, and never the main one.
// The privacy question ("BudsSwitch would like to use Bluetooth") is asked through CoreBluetooth, which
// asks without blocking; a first IOBluetooth call would hold the main thread until it is answered.

#import <Foundation/Foundation.h>
#import <CoreBluetooth/CoreBluetooth.h>
#import <IOBluetooth/IOBluetooth.h>
#include <errno.h>
#include <string.h>

typedef void (*bs_link_fn)(uint64_t address, int connected);
typedef void (*bs_radio_fn)(int present);

// The same layout as MacBluetooth.Device.
typedef struct {
    uint64_t address;
    int32_t connected;
    char name[248];
} bs_device;

static const int64_t HOP_WAIT_NS = 15 * (int64_t)NSEC_PER_SEC;
static const int64_t SDP_WAIT_NS = 6 * (int64_t)NSEC_PER_SEC;

static bs_link_fn gLink;
static bs_radio_fn gRadio;
// Main thread only: whether the user allowed Bluetooth and the notifications are registered, whether the
// radio is on, and the addresses whose link is up as the notifications told it. IOBluetoothDevice's
// isConnected alone was seen to say NO during a working session.
static BOOL gReady, gPowered;
static NSMutableSet<NSNumber *> *gUp;

/// Runs the block on the main thread and waits for it; NO when the main thread did not get to it in time.
/// The block must not use the caller's stack: after a NO it may still run later.
static BOOL on_main(void (^block)(void)) {
    if ([NSThread isMainThread]) {
        block();
        return YES;
    }
    dispatch_semaphore_t done = dispatch_semaphore_create(0);
    dispatch_async(dispatch_get_main_queue(), ^{
        block();
        dispatch_semaphore_signal(done);
    });
    return dispatch_semaphore_wait(done, dispatch_time(DISPATCH_TIME_NOW, HOP_WAIT_NS)) == 0;
}

/// An address the way Windows writes it into a number: 00:1A:7D:DA:11:AA is 0x001A7DDA11AA.
static uint64_t address_of(IOBluetoothDevice *device) {
    const BluetoothDeviceAddress *address = [device getAddress];
    if (address == NULL) return 0;
    uint64_t value = 0;
    for (int i = 0; i < 6; i++) value = (value << 8) | address->data[i];
    return value;
}

static IOBluetoothDevice *device_at(uint64_t address) {
    BluetoothDeviceAddress bytes;
    for (int i = 5; i >= 0; i--) {
        bytes.data[i] = (UInt8)(address & 0xFF);
        address >>= 8;
    }
    return [IOBluetoothDevice deviceWithAddress:&bytes];
}

// ---- links and the radio ----

@interface BSWatcher : NSObject <CBCentralManagerDelegate>
- (void)begin;
@end

@implementation BSWatcher {
    CBCentralManager *_central;
    IOBluetoothUserNotification *_connects;
    NSMutableDictionary<NSNumber *, IOBluetoothUserNotification *> *_disconnects;
}

/// Creating the manager is what makes macOS ask the user, once; the answer and every change of the
/// radio arrive in centralManagerDidUpdateState.
- (void)begin {
    _disconnects = [NSMutableDictionary dictionary];
    _central = [[CBCentralManager alloc] initWithDelegate:self queue:dispatch_get_main_queue()
                                                  options:@{CBCentralManagerOptionShowPowerAlertKey: @NO}];
}

- (void)centralManagerDidUpdateState:(CBCentralManager *)central {
    if (CBManager.authorization != CBManagerAuthorizationAllowedAlways) return;
    BOOL powered = central.state == CBManagerStatePoweredOn;
    if (!gReady) {
        gReady = YES;
        // Links that are already up get no notification of their own on every system version.
        for (IOBluetoothDevice *device in [IOBluetoothDevice pairedDevices]) {
            if ([device isConnected]) [self note:device];
        }
        _connects = [IOBluetoothDevice registerForConnectNotifications:self selector:@selector(connected:device:)];
    } else if (powered == gPowered) {
        return;
    }
    gPowered = powered;
    if (!powered) [gUp removeAllObjects];
    if (gRadio != NULL) gRadio(powered ? 1 : 0);
}

/// Remembers that the link is up and asks to be told when it goes down. YES when that was news.
- (BOOL)note:(IOBluetoothDevice *)device {
    NSNumber *key = @(address_of(device));
    if (_disconnects[key] == nil) {
        IOBluetoothUserNotification *notification =
            [device registerForDisconnectNotification:self selector:@selector(disconnected:device:)];
        if (notification != nil) _disconnects[key] = notification;
    }
    if ([gUp containsObject:key]) return NO;
    [gUp addObject:key];
    return YES;
}

- (void)connected:(IOBluetoothUserNotification *)notification device:(IOBluetoothDevice *)device {
    if (device == nil) return;
    if ([self note:device] && gLink != NULL) gLink(address_of(device), 1);
}

- (void)disconnected:(IOBluetoothUserNotification *)notification device:(IOBluetoothDevice *)device {
    if (device == nil) return;
    NSNumber *key = @(address_of(device));
    [notification unregister];
    [_disconnects removeObjectForKey:key];
    if (![gUp containsObject:key]) return;
    [gUp removeObject:key];
    if (gLink != NULL) gLink(key.unsignedLongLongValue, 0);
}

// What openConnection: tells its target; the link notification is what the program acts on.
- (void)connectionComplete:(IOBluetoothDevice *)device status:(IOReturn)status {
}

@end

static BSWatcher *gWatcher;

/// Starts watching. Returns what the user has decided about Bluetooth for this program so far:
/// 0 not asked yet (macOS asks now), 1 restricted, 2 denied, 3 allowed.
int bs_start(bs_link_fn link, bs_radio_fn radio) {
    gLink = link;
    gRadio = radio;
    int decided = (int)CBManager.authorization;
    void (^begin)(void) = ^{
        if (gWatcher != nil) return;
        gUp = [NSMutableSet set];
        gWatcher = [[BSWatcher alloc] init];
        [gWatcher begin];
    };
    if ([NSThread isMainThread]) begin();
    else dispatch_async(dispatch_get_main_queue(), begin);
    return decided;
}

/// Whether a radio is on and allowed, and its address; the address stays 0 when macOS does not tell it,
/// which is no reason to call the radio missing.
int bs_radio(uint64_t *address) {
    __block uint64_t value = 0;
    __block int present = 0;
    on_main(^{
        if (!gReady || !gPowered) return;
        present = 1;
        NSString *text = [[IOBluetoothHostController defaultController] addressAsString];
        uint64_t digits = 0;
        int count = 0;
        for (NSUInteger i = 0; i < text.length; i++) {
            unichar c = [text characterAtIndex:i];
            int digit = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
            if (digit < 0) continue;
            digits = (digits << 4) | (uint64_t)digit;
            count++;
        }
        if (count == 12) value = digits;
    });
    *address = value;
    return present;
}

/// The paired devices as macOS remembers them; returns how many were written.
int bs_paired(bs_device *devices, int capacity) {
    NSMutableData *found = [NSMutableData data];
    BOOL asked = on_main(^{
        if (!gReady) return;
        for (IOBluetoothDevice *device in [IOBluetoothDevice pairedDevices]) {
            bs_device entry;
            memset(&entry, 0, sizeof entry);
            entry.address = address_of(device);
            entry.connected = [device isConnected] || [gUp containsObject:@(entry.address)] ? 1 : 0;
            const char *name = device.name.UTF8String;
            if (name != NULL) strlcpy(entry.name, name, sizeof entry.name);
            [found appendBytes:&entry length:sizeof entry];
        }
    });
    if (!asked) return 0;
    int count = (int)(found.length / sizeof(bs_device));
    if (count > capacity) count = capacity;
    if (count > 0) memcpy(devices, found.bytes, (size_t)count * sizeof(bs_device));
    return count;
}

/// Asks macOS to connect a paired device, as its own Bluetooth menu does. 1 when the request went out.
/// Unlike the opening of a channel, this call was not taken from a program that has run it on earbuds.
int bs_connect(uint64_t address) {
    __block int asked = 0;
    on_main(^{
        if (!gReady || !gPowered) return;
        IOBluetoothDevice *device = device_at(address);
        if (device != nil && [device openConnection:gWatcher] == kIOReturnSuccess) asked = 1;
    });
    return asked;
}

// ---- a serial channel ----

@interface BSChannel : NSObject <IOBluetoothRFCOMMChannelDelegate>
@property (readonly) dispatch_semaphore_t settled;
@property (readonly) BOOL isOpen;
@property (readonly) int error;
@property (readonly) IOReturn status;
- (instancetype)initWithAddress:(uint64_t)address service:(NSData *)service;
- (void)begin;
- (int)receive:(uint8_t *)buffer length:(int)length;
- (int)wait:(int)milliseconds;
- (int)send:(const uint8_t *)bytes length:(int)length;
- (void)shut;
@end

@implementation BSChannel {
    uint64_t _address;
    NSData *_service;
    // Main thread only.
    IOBluetoothDevice *_device;
    IOBluetoothRFCOMMChannel *_channel;
    BOOL _asking, _settledOnce;
    // Guarded by _gate: what arrived and was not read yet, and whether more can come.
    NSCondition *_gate;
    NSMutableData *_received;
    BOOL _closed;
}

- (instancetype)initWithAddress:(uint64_t)address service:(NSData *)service {
    if ((self = [super init]) != nil) {
        _address = address;
        _service = service;
        _gate = [[NSCondition alloc] init];
        _received = [NSMutableData data];
        _settled = dispatch_semaphore_create(0);
    }
    return self;
}

/// Tells the thread that waits in bs_open how the opening ended, once.
- (void)settle:(int)error status:(IOReturn)status {
    if (_settledOnce) return;
    _settledOnce = YES;
    _error = error;
    _status = status;
    _isOpen = error == 0;
    dispatch_semaphore_signal(_settled);
}

/// Main thread: asks the device for its services afresh, then opens the channel of ours.
- (void)begin {
    if (!gReady || !gPowered) {
        [self settle:ENODEV status:kIOReturnNotReady];
        return;
    }
    _device = device_at(_address);
    if (_device == nil) {
        [self settle:ENODEV status:kIOReturnNoDevice];
        return;
    }
    _asking = YES;
    // Without a filter: a query for one UUID has failed silently since macOS 13.
    IOReturn status = [_device performSDPQuery:self uuids:@[]];
    if (status != kIOReturnSuccess) {
        // The records macOS kept from pairing may do.
        [self resolve];
        return;
    }
    __weak BSChannel *weak = self;
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, SDP_WAIT_NS), dispatch_get_main_queue(), ^{
        [weak resolve];
    });
}

- (void)sdpQueryComplete:(IOBluetoothDevice *)device status:(IOReturn)status {
    [self resolve];
}

- (void)resolve {
    if (!_asking) return;
    _asking = NO;
    if (_settledOnce) return;
    IOBluetoothSDPUUID *uuid = [IOBluetoothSDPUUID uuidWithBytes:_service.bytes length:(unsigned)_service.length];
    IOBluetoothSDPServiceRecord *record = [_device getServiceRecordForUUID:uuid];
    if (record == nil) {
        [self settle:ENOENT status:kIOReturnNotFound];
        return;
    }
    BluetoothRFCOMMChannelID number = 0;
    IOReturn status = [record getRFCOMMChannelID:&number];
    if (status != kIOReturnSuccess) {
        [self settle:ENXIO status:status];
        return;
    }
    IOBluetoothRFCOMMChannel *channel = nil;
    status = [_device openRFCOMMChannelAsync:&channel withChannelID:number delegate:self];
    _channel = channel;
    if (status != kIOReturnSuccess && channel == nil) {
        [self settle:(status == kIOReturnExclusiveAccess || status == kIOReturnBusy ? EADDRINUSE : ECONNREFUSED) status:status];
    }
}

- (void)rfcommChannelOpenComplete:(IOBluetoothRFCOMMChannel *)rfcommChannel status:(IOReturn)error {
    // The open was seen to report an error while the channel was in fact open.
    if (error == kIOReturnSuccess || [rfcommChannel isOpen]) {
        _channel = rfcommChannel;
        [self settle:0 status:error];
    } else {
        [self settle:(error == kIOReturnExclusiveAccess || error == kIOReturnBusy ? EADDRINUSE : ECONNREFUSED) status:error];
    }
}

- (void)rfcommChannelData:(IOBluetoothRFCOMMChannel *)rfcommChannel data:(void *)dataPointer length:(size_t)dataLength {
    if (dataPointer == NULL || dataLength == 0) return;
    [_gate lock];
    if (!_closed) [_received appendBytes:dataPointer length:dataLength];
    [_gate signal];
    [_gate unlock];
}

- (void)rfcommChannelClosed:(IOBluetoothRFCOMMChannel *)rfcommChannel {
    [_gate lock];
    _closed = YES;
    [_gate broadcast];
    [_gate unlock];
    // Before the open was answered this is the answer; afterwards it only stops the sending.
    [self settle:ECONNREFUSED status:kIOReturnNotOpen];
    _isOpen = NO;
}

/// The bytes read; 0 when the channel is closed and nothing is left.
- (int)receive:(uint8_t *)buffer length:(int)length {
    [_gate lock];
    while (_received.length == 0 && !_closed) [_gate wait];
    NSUInteger count = MIN((NSUInteger)MAX(length, 0), _received.length);
    if (count > 0) {
        memcpy(buffer, _received.bytes, count);
        [_received replaceBytesInRange:NSMakeRange(0, count) withBytes:NULL length:0];
    }
    [_gate unlock];
    return (int)count;
}

/// 1 when a read would not wait (bytes are there or the channel closed), 0 when the time ran out.
- (int)wait:(int)milliseconds {
    NSDate *until = [NSDate dateWithTimeIntervalSinceNow:milliseconds / 1000.0];
    [_gate lock];
    BOOL inTime = YES;
    while (_received.length == 0 && !_closed && inTime) inTime = [_gate waitUntilDate:until];
    int readable = _received.length > 0 || _closed ? 1 : 0;
    [_gate unlock];
    return readable;
}

/// Writes in pieces no longer than the channel takes at once. The bytes sent, or -1.
- (int)send:(const uint8_t *)bytes length:(int)length {
    if (length <= 0) return 0;
    NSData *copy = [NSData dataWithBytes:bytes length:(NSUInteger)length];
    __block int sent = -1;
    on_main(^{
        IOBluetoothRFCOMMChannel *channel = self->_channel;
        if (channel == nil || !self->_isOpen) return;
        NSUInteger most = MAX((NSUInteger)[channel getMTU], (NSUInteger)1);
        const uint8_t *from = copy.bytes;
        NSUInteger offset = 0;
        while (offset < copy.length) {
            NSUInteger piece = MIN(most, copy.length - offset);
            if ([channel writeSync:(void *)(from + offset) length:(UInt16)piece] != kIOReturnSuccess) return;
            offset += piece;
        }
        sent = (int)copy.length;
    });
    return sent;
}

/// Closes the channel and wakes a thread that waits in receive.
- (void)shut {
    [_gate lock];
    _closed = YES;
    [_gate broadcast];
    [_gate unlock];
    void (^close)(void) = ^{
        self->_asking = NO;
        self->_isOpen = NO;
        IOBluetoothRFCOMMChannel *channel = self->_channel;
        self->_channel = nil;
        [channel setDelegate:nil];
        [channel closeChannel];
    };
    if ([NSThread isMainThread]) close();
    else dispatch_async(dispatch_get_main_queue(), close);
}

@end

/// Closes a channel that did not open and keeps the object for two more minutes. IOBluetooth may still
/// hold it as the target of the services query, and nothing says that it holds it strongly: an answer
/// that comes late must find the object, not freed memory.
static void give_up(BSChannel *channel) {
    [channel shut];
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 120 * (int64_t)NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        (void)channel;
    });
}

/// Opens the serial channel of a service (16 bytes, as the UUID is written) on a device; waits for it.
/// NULL when it did not open: error says why as an errno value, status holds what IOBluetooth returned.
void *bs_open(uint64_t address, const uint8_t *service, int timeout_ms, int *error, int *status) {
    *status = 0;
    if ([NSThread isMainThread]) {
        // The answers arrive on this very thread; waiting for them here would never end.
        *error = EDEADLK;
        return NULL;
    }
    BSChannel *channel = [[BSChannel alloc] initWithAddress:address service:[NSData dataWithBytes:service length:16]];
    dispatch_async(dispatch_get_main_queue(), ^{
        [channel begin];
    });
    if (dispatch_semaphore_wait(channel.settled, dispatch_time(DISPATCH_TIME_NOW, timeout_ms * (int64_t)NSEC_PER_MSEC)) != 0) {
        give_up(channel);
        *error = ETIMEDOUT;
        return NULL;
    }
    *status = (int)channel.status;
    if (!channel.isOpen) {
        give_up(channel);
        *error = channel.error;
        return NULL;
    }
    *error = 0;
    return (void *)CFBridgingRetain(channel);
}

int bs_receive(void *channel, uint8_t *buffer, int length) {
    return [(__bridge BSChannel *)channel receive:buffer length:length];
}

int bs_wait(void *channel, int milliseconds) {
    return [(__bridge BSChannel *)channel wait:milliseconds];
}

int bs_send(void *channel, const uint8_t *bytes, int length) {
    return [(__bridge BSChannel *)channel send:bytes length:length];
}

void bs_close(void *channel) {
    [(__bridge BSChannel *)channel shut];
}

/// Gives the channel's memory back; nothing may use the pointer afterwards.
void bs_release(void *channel) {
    CFRelease(channel);
}

/// A check for the build machines, which have no Bluetooth: plays IOBluetooth's part towards a channel
/// and reads what comes out. 0 when all is well, otherwise the number of the step that failed.
int bs_check(void) {
    BSChannel *channel = [[BSChannel alloc] initWithAddress:0 service:[NSData data]];
    id<IOBluetoothRFCOMMChannelDelegate> delegate = channel;
    uint8_t sent[3] = {0xFD, 0x04, 0x00}, read[8];
    if (![channel respondsToSelector:@selector(rfcommChannelData:data:length:)]
        || ![channel respondsToSelector:@selector(rfcommChannelOpenComplete:status:)]
        || ![channel respondsToSelector:@selector(rfcommChannelClosed:)]) return 1;
    if ([channel wait:0] != 0) return 2;
    [delegate rfcommChannelData:nil data:sent length:sizeof sent];
    if ([channel wait:0] != 1) return 3;
    if ([channel receive:read length:2] != 2 || read[0] != 0xFD || read[1] != 0x04) return 4;
    if ([channel receive:read length:sizeof read] != 1 || read[0] != 0x00) return 5;
    [delegate rfcommChannelClosed:nil];
    if ([channel wait:0] != 1 || [channel receive:read length:sizeof read] != 0) return 6;
    if (channel.isOpen || dispatch_semaphore_wait(channel.settled, DISPATCH_TIME_NOW) != 0) return 7;
    if (![IOBluetoothDevice respondsToSelector:@selector(pairedDevices)]
        || ![IOBluetoothDevice respondsToSelector:@selector(registerForConnectNotifications:selector:)]
        || ![IOBluetoothDevice instancesRespondToSelector:@selector(performSDPQuery:uuids:)]
        || ![IOBluetoothDevice instancesRespondToSelector:@selector(openRFCOMMChannelAsync:withChannelID:delegate:)]
        || ![IOBluetoothRFCOMMChannel instancesRespondToSelector:@selector(writeSync:length:)]
        || ![IOBluetoothHostController instancesRespondToSelector:@selector(addressAsString)]) return 8;
    return 0;
}
