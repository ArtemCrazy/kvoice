#include <zlib.h>

static BOOL shortLayoutWord(NSString *word,NSUInteger row) {
    if(word.length>3)return NO;
    static NSArray *rows;
    static dispatch_once_t once;
    dispatch_once(&once,^{
        NSString *path=[[[NSBundle mainBundle] resourcePath] stringByAppendingPathComponent:@"layout-short.txt"];
        NSString *data=[NSString stringWithContentsOfFile:path encoding:NSUTF8StringEncoding error:NULL];
        NSMutableArray *sets=[NSMutableArray array];
        for(NSString *line in [[data stringByReplacingOccurrencesOfString:@"\r" withString:@""] componentsSeparatedByString:@"\n"])
            [sets addObject:[NSSet setWithArray:[line componentsSeparatedByString:@" "]]];
        rows=[sets copy];
    });
    return row<rows.count && [rows[row] containsObject:word.lowercaseString];
}

// The dictionary and its flags are identical to the Windows build.
static int layoutFlags(NSString *word,NSInteger *identifier) {
    if(word.length==2) {
        NSString *key=word.lowercaseString;
        for(NSUInteger row=0;row<2;row++)if(shortLayoutWord(key,row)) {
            if(identifier)*identifier=[key isEqualToString:@"ты"]?2147483647:
                (0x40000000 | ([key characterAtIndex:0]<<16) | [key characterAtIndex:1]);
            return row==0?3:9;
        }
    }
    static NSData *index;
    if(!index) {
        NSString *path=[[[NSBundle mainBundle] resourcePath] stringByAppendingPathComponent:@"layout.lex.gz"];
        gzFile file=gzopen(path.fileSystemRepresentation,"rb");
        if(!file)return 0;
        NSMutableData *buffer=[NSMutableData data];
        uint8_t block[32768];
        int n;
        while((n=gzread(file,block,sizeof(block)))>0)[buffer appendBytes:block length:n];
        if(gzclose(file)!=Z_OK || n!=0)return 0;
        index=buffer;
    }
    const unsigned char *data=index.bytes;
    NSString *lower=word.lowercaseString;
    const char *key=lower.UTF8String;
    if(!key)return 0;
    size_t length=strlen(key),lo=0,hi=index.length;
    while(lo<hi) {
        size_t row=lo+(hi-lo)/2;
        while(row>lo && data[row-1]!=10)row--;
        const unsigned char *limit=memchr(data+row,10,hi-row);
        if(!limit || limit==data+row)return 0;
        size_t end=limit-data,count=end-row-1;
        int cmp=memcmp(key,data+row,MIN(count,length));
        if(!cmp)cmp=length>count?1:length<count?-1:0;
        if(!cmp) {
            if(identifier)*identifier=(NSInteger)row;
            return data[end-1]-'0';
        }
        if(cmp>0)lo=end+1;else hi=row;
    }
    return 0;
}
static NSInteger layoutId(NSString *word) {
    NSInteger identifier=-1;
    layoutFlags(word,&identifier);
    return identifier;
}
static NSDictionary *layoutShortcuts(NSString *lines) {
    NSMutableDictionary *result=[NSMutableDictionary dictionary];
    NSCharacterSet *space=[NSCharacterSet whitespaceAndNewlineCharacterSet];
    for(NSString *line in [lines componentsSeparatedByString:@"\n"]) {
        if(![line stringByTrimmingCharactersInSet:space].length)continue;
        NSRange eq=[line rangeOfString:@"="];
        if(eq.location==NSNotFound)return nil;
        NSString *key=[[[line substringToIndex:eq.location] stringByTrimmingCharactersInSet:space] lowercaseString];
        NSString *value=[[line substringFromIndex:eq.location+1] stringByTrimmingCharactersInSet:space];
        if(key.length<2 || key.length>32 || !value.length || value.length>240 || result[key] ||
            [value rangeOfCharacterFromSet:[NSCharacterSet characterSetWithCharactersInString:@"\r\n\t"]].location!=NSNotFound)return nil;
        for(NSUInteger i=0;i<key.length;i++) {
            unichar c=[key characterAtIndex:i];
            if(c!=';' && c!='_' && ![[NSCharacterSet alphanumericCharacterSet] characterIsMember:c])return nil;
        }
        result[key]=value;
    }
    return result;
}
static NSString *layoutCase(NSString *word) {
    if([word isEqualToString:word.uppercaseString])return word.lowercaseString;
    if(![word isEqualToString:word.lowercaseString])return word.uppercaseString;
    NSRange first=[word rangeOfCharacterFromSet:[NSCharacterSet letterCharacterSet]];
    if(first.location==NSNotFound)return word;
    return [word stringByReplacingCharactersInRange:first withString:[word substringWithRange:first].uppercaseString];
}
static NSString *const learnedKey=@"layout-skip-v1";
static BOOL layoutSuppressed(NSString *word) {
    NSArray *ids=[[NSUserDefaults standardUserDefaults] arrayForKey:learnedKey];
    if(!ids.count)return NO;
    if([ids containsObject:@(layoutId(word))])return YES;
    for(NSUInteger n=4;n<word.length && n<=8;n++)
        if([ids containsObject:@(layoutId([word substringToIndex:n]))])return YES;
    return NO;
}
static void learnLayout(NSString *word,BOOL automatic,int pid,AXUIElementRef editor) {
    static NSInteger last=-1;
    static int owner;
    static CFHashCode field;
    static double when;
    word=[word stringByTrimmingCharactersInSet:[NSCharacterSet characterSetWithCharactersInString:@" .,!?;:"]];
    if(automatic) {
        last=layoutId(word);owner=pid;field=CFHash(editor);when=NSProcessInfo.processInfo.systemUptime;
    } else if(last>=0 && owner==pid && CFHash(editor)==field && NSProcessInfo.processInfo.systemUptime-when<30) {
        for(NSUInteger n=3;n<=word.length;n++) {
            if(layoutId([word substringToIndex:n])!=last)continue;
            NSUserDefaults *defaults=[NSUserDefaults standardUserDefaults];
            NSArray *ids=[defaults arrayForKey:learnedKey]?:@[];
            if(ids.count<4096 && ![ids containsObject:@(last)])
                [defaults setObject:[ids arrayByAddingObject:@(last)] forKey:learnedKey];
            break;
        }
        last=-1;
    }
}
typedef enum {LayoutManual,LayoutSpace,LayoutLive,LayoutCase} LayoutMode;
static NSString *lastLayoutWord(NSString *text) {
    NSString *trimmed=[text stringByTrimmingCharactersInSet:[NSCharacterSet characterSetWithCharactersInString:@" .,!?;:\t\r\n"]];
    return [trimmed componentsSeparatedByCharactersInSet:[NSCharacterSet whitespaceAndNewlineCharacterSet]].lastObject;
}
static BOOL matchesLayout(NSInteger identifier,NSString *word) {
    if(identifier<0)return NO;
    if(layoutId(word)==identifier)return YES;
    for(NSUInteger n=4;n<word.length && n<=8;n++)
        if(layoutId([word substringToIndex:n])==identifier)return YES;
    return NO;
}
