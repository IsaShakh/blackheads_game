#import <Foundation/Foundation.h>
#import <CoreHaptics/CoreHaptics.h>

// Unity calls both functions on the main thread. The engine idles between gestures.
static CHHapticEngine *engine;
static NSData *pulse;

extern "C" void BlackheadsPrepareHaptics()
{
    if (!CHHapticEngine.capabilitiesForHardware.supportsHaptics) return;
    if (!engine) {
        engine = [[CHHapticEngine alloc] initAndReturnError:nil];
        engine.playsHapticsOnly = YES;
        engine.autoShutdownEnabled = YES;
        NSDictionary *pattern = @{
            @"Version": @1,
            @"Pattern": @[@{@"Event": @{
                @"Time": @0, @"EventType": @"HapticTransient",
                @"EventParameters": @[
                    @{@"ParameterID": @"HapticIntensity", @"ParameterValue": @0.55},
                    @{@"ParameterID": @"HapticSharpness", @"ParameterValue": @0.45}
                ]
            }}]
        };
        pulse = [NSJSONSerialization dataWithJSONObject:pattern options:0 error:nil];
    }
    [engine startWithCompletionHandler:nil];
}

extern "C" void BlackheadsPlayHaptic()
{
    if (engine && pulse) [engine playPatternFromData:pulse error:nil];
}
