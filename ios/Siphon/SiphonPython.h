#import <Foundation/Foundation.h>

NS_ASSUME_NONNULL_BEGIN

/// The small bridge between Swift and the Python inside the app (../engine/siphon_engine.py).
@interface SiphonPython : NSObject
/// Called for progress, log lines and so on. Return YES to stop the job. Runs on a background thread.
@property (class, nonatomic, copy, nullable) BOOL (^onEvent)(NSString *job, NSString *json);
/// Starts Python once. Returns nil when it worked, otherwise what went wrong.
+ (nullable NSString *)startWithHome:(NSString *)home folders:(NSArray<NSString *> *)folders;
/// Calls siphon_engine.<function>(json) and returns its JSON answer.
+ (NSString *)call:(NSString *)function json:(NSString *)json;
/// Runs JavaScript in JavaScriptCore and returns what it printed with console.log.
+ (nullable NSString *)runJavaScript:(NSString *)code error:(NSString *_Nullable *_Nullable)error;
@end

NS_ASSUME_NONNULL_END
