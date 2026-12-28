#import <CommonCrypto/CommonDigest.h>
#include <stdio.h>
#include <unistd.h>

static NSString *const releaseRoot=@"https://github.com/ArtemCrazy/kvoice/releases/";
static NSString *installedVersion(void) {
    return [[NSBundle mainBundle] objectForInfoDictionaryKey:@"CFBundleShortVersionString"];
}
static BOOL validVersion(NSString *version) {
    unsigned a,b,c;
    return [version isKindOfClass:[NSString class]] && [version length]<=17 &&
        sscanf([version UTF8String],"%u.%u.%u",&a,&b,&c)==3 &&
        a<65536 && b<65536 && c<65536 &&
        [version isEqualToString:[NSString stringWithFormat:@"%u.%u.%u",a,b,c]];
}
static NSDictionary *verifyRelease(NSData *data) {
    if([data length]<=384 || [data length]>8192)return nil;
    NSData *sig=[data subdataWithRange:NSMakeRange(0,384)];
    NSData *body=[data subdataWithRange:NSMakeRange(384,[data length]-384)];
    NSString *path=[[[NSBundle mainBundle] resourcePath] stringByAppendingPathComponent:@"update.cer"];
    NSData *der=[NSData dataWithContentsOfFile:path];
    if(!der)return nil;
    SecCertificateRef cert=SecCertificateCreateWithData(NULL,(__bridge CFDataRef)der);
    if(!cert)return nil;
    SecKeyRef key=SecCertificateCopyKey(cert);
    CFRelease(cert);
    if(!key)return nil;
    BOOL verified=SecKeyVerifySignature(key,kSecKeyAlgorithmRSASignatureMessagePKCS1v15SHA256,
        (__bridge CFDataRef)body,(__bridge CFDataRef)sig,NULL);
    CFRelease(key);
    if(!verified)return nil;
    NSDictionary *info=[NSJSONSerialization JSONObjectWithData:body options:0 error:NULL];
    if(![info isKindOfClass:[NSDictionary class]] || !validVersion(info[@"version"]) ||
       ![info[@"notes"] isKindOfClass:[NSString class]] || ![info[@"notes"] length] || [info[@"notes"] length]>500 ||
       ![info[@"macos"] isKindOfClass:[NSString class]] || [info[@"macos"] length]!=64)return nil;
    return info;
}
static void fetchRelease(NSString *relative,NSUInteger limit,void (^done)(NSData *,long)) {
    NSURLSessionConfiguration *config=[NSURLSessionConfiguration ephemeralSessionConfiguration];
    [config setTimeoutIntervalForResource:limit==8192?18:180];
    NSURLSession *client=[NSURLSession sessionWithConfiguration:config delegate:nil delegateQueue:nil];
    NSURL *url=[NSURL URLWithString:[releaseRoot stringByAppendingString:relative]];
    [[client downloadTaskWithURL:url completionHandler:^(NSURL *local,NSURLResponse *response,NSError *error) {
        long code=[(NSHTTPURLResponse *)response statusCode];
        NSData *data=nil;
        if(!error && code==200 && [[response.URL scheme] isEqualToString:@"https"]) {
            NSData *file=[NSData dataWithContentsOfURL:local options:NSDataReadingMappedIfSafe error:NULL];
            if([file length]<=limit)data=file;
        }
        done(data,code);
    }] resume];
    [client finishTasksAndInvalidate];
}
static BOOL matchesArchive(NSData *data,NSString *hash) {
    if(![data length] || [data length]>104857600)return NO;
    unsigned char digest[CC_SHA256_DIGEST_LENGTH];
    CC_SHA256([data bytes],(CC_LONG)[data length],digest);
    char hex[65];
    for(int i=0;i<32;i++)snprintf(hex+2*i,3,"%02X",digest[i]);
    return [hash isEqualToString:[NSString stringWithUTF8String:hex]];
}
static BOOL runUpdateTool(NSString *path,NSArray *args,BOOL wait) {
    NSTask *task=[NSTask new];
    [task setExecutableURL:[NSURL fileURLWithPath:path]];
    [task setArguments:args];
    if(![task launchAndReturnError:NULL])return NO;
    if(!wait)return YES;
    [task waitUntilExit];
    return [task terminationStatus]==0;
}
static NSString *preparePackage(NSData *data,NSDictionary *info) {
    if(!matchesArchive(data,info[@"macos"]))return nil;
    NSFileManager *fm=[NSFileManager defaultManager];
    NSString *path=[[NSBundle mainBundle] bundlePath];
    NSString *dir=[[path stringByDeletingLastPathComponent] stringByAppendingPathComponent:
        [@".kvoice-" stringByAppendingString:[[NSUUID UUID] UUIDString]]];
    if(![fm createDirectoryAtPath:dir withIntermediateDirectories:NO attributes:@{NSFilePosixPermissions:@0700} error:NULL])return nil;
    NSString *zip=[dir stringByAppendingPathComponent:@"release.zip"];
    NSString *app=[dir stringByAppendingPathComponent:@"KorovaiDictation.app"];
    NSString *bin=[app stringByAppendingPathComponent:@"Contents/MacOS/KorovaiDictation"];
    if([data writeToFile:zip atomically:YES] && runUpdateTool(@"/usr/bin/ditto",@[@"-x",@"-k",zip,dir],YES) &&
       runUpdateTool(@"/usr/bin/codesign",@[@"--verify",@"--strict",@"--deep",app],YES) &&
       [[NSDictionary dictionaryWithContentsOfFile:[app stringByAppendingPathComponent:@"Contents/Info.plist"]][@"CFBundleShortVersionString"] isEqualToString:info[@"version"]] &&
       runUpdateTool(bin,@[@"--check-model"],YES))return dir;
    [fm removeItemAtPath:dir error:NULL];
    return nil;
}
// Both directories are on the same volume. Keep the old bundle until launch succeeds.
static BOOL replaceBundle(NSString *dir) {
    NSString *app=[dir stringByAppendingPathComponent:@"KorovaiDictation.app"];
    NSString *path=[[NSBundle mainBundle] bundlePath];
    if(renamex_np([path fileSystemRepresentation],[app fileSystemRepresentation],RENAME_SWAP)){
        [[NSFileManager defaultManager] removeItemAtPath:dir error:NULL];
        return NO;
    }
    if(runUpdateTool([path stringByAppendingPathComponent:@"Contents/MacOS/KorovaiDictation"],@[@"--after-update"],NO))return YES;
    if(!renamex_np([path fileSystemRepresentation],[app fileSystemRepresentation],RENAME_SWAP))
        [[NSFileManager defaultManager] removeItemAtPath:dir error:NULL];
    return NO;
}
