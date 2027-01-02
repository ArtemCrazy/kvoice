#import "LayoutDictionary.h"
// Only request the current selection or a bounded range preceding the caret.
static BOOL layoutListed(NSString *list,NSString *word,BOOL app) {
    NSCharacterSet *separators=[NSCharacterSet characterSetWithCharactersInString:app?@",;\r\n":@",; \t\r\n"];
    for(NSString *item in [list componentsSeparatedByCharactersInSet:separators]) {
        NSString *s=[[item stringByTrimmingCharactersInSet:[NSCharacterSet whitespaceCharacterSet]] lowercaseString];
        if(app && [s hasSuffix:@".app"])s=[s substringToIndex:s.length-4];
        if([s isEqualToString:[word lowercaseString]])return YES;
    }
    return NO;
}
static NSString *planLayout(NSString *text,BOOL selection,LayoutMode mode,NSDictionary *config,NSUInteger *size,BOOL *ru,BOOL *switchLanguage) {
    BOOL live=mode==LayoutLive,automatic=live || mode==LayoutSpace;
    *switchLanguage=NO;
    NSString *exceptions=config[@"layoutWords"]?:@"";
    NSDictionary *shortcuts=automatic?layoutShortcuts(config[@"layoutSnippets"]):nil;
    static NSArray *table;

    if(!table) {
        NSString *path=[[[NSBundle mainBundle] resourcePath] stringByAppendingPathComponent:@"layout.txt"];
        NSString *data=[NSString stringWithContentsOfFile:path encoding:NSUTF8StringEncoding error:NULL];
        table=[[data stringByReplacingOccurrencesOfString:@"\r" withString:@""] componentsSeparatedByString:@"\n"];
    }
    BOOL boundary=[text hasSuffix:@" "] || [text hasSuffix:@"\u00a0"];
    if(table.count<2 || !text.length || text.length>4096 || (automatic && (selection || live==boundary)))return nil;
    NSUInteger end=text.length,start=0;
    NSCharacterSet *space=[NSCharacterSet whitespaceAndNewlineCharacterSet];
    if(!selection) {
        while(end && ([text characterAtIndex:end-1]==' ' || [text characterAtIndex:end-1]=='\t' || [text characterAtIndex:end-1]==0xa0))end--;
        start=end;
        while(start && ![space characterIsMember:[text characterAtIndex:start-1]])start--;
        if(start==end || end-start>48 || (!start && text.length>=64))return nil;
    }
    NSString *word=[text substringWithRange:NSMakeRange(start,end-start)];
    *size=text.length-start;
    if(mode==LayoutCase)return [layoutCase(word) stringByAppendingString:[text substringFromIndex:end]];
    if(mode==LayoutSpace && shortcuts[word.lowercaseString])
        return layoutListed(exceptions,word,NO)?nil:[shortcuts[word.lowercaseString] stringByAppendingString:[text substringFromIndex:end]];
    if(!live && !selection && [@".,!?:;" rangeOfString:[word substringFromIndex:word.length-1]].location!=NSNotFound) {
        word=[word substringToIndex:word.length-1];end--;
    }
    if(live && (word.length<2 || word.length>8))return nil;
    NSCharacterSet *upper=[NSCharacterSet uppercaseLetterCharacterSet];
    NSCharacterSet *alpha=[NSCharacterSet letterCharacterSet];
    int balance=0;
    for(NSUInteger i=0;i<word.length;i++) {
        unichar c=[word characterAtIndex:i];
        if(automatic && i && [upper characterIsMember:c])return nil;
        if((c>='a' && c<='z') || (c>='A' && c<='Z'))balance++;
        if((c>=0x410 && c<=0x44f) || c==0x401 || c==0x451)balance--;
    }
    if(!balance)return nil;
    *ru=balance>0;
    NSString *from=table[*ru?0:1],*to=table[*ru?1:0];
    NSMutableString *output=[NSMutableString string];
    for(NSUInteger i=0;i<word.length;i++) {
        NSString *key=[word substringWithRange:NSMakeRange(i,1)];
        NSRange k=[from rangeOfString:key.lowercaseString];
        BOOL trailing=i+1==word.length || [space characterIsMember:[word characterAtIndex:i+1]];
        if(k.location!=NSNotFound && !(trailing && [@".,;/" rangeOfString:key].location!=NSNotFound)) {
            key=[to substringWithRange:k];
            if([upper characterIsMember:[word characterAtIndex:i]])key=key.uppercaseString;
        }
        [output appendString:key];
    }
    if(automatic) {
        if(*ru && !live && end<text.length && !(layoutFlags(word,NULL)&1) && !(layoutFlags(output,NULL)&(2|8))) {
            NSString *last=[text substringWithRange:NSMakeRange(end,1)];
            NSRange key=[from rangeOfString:last];
            if(key.location!=NSNotFound && [@".,;" rangeOfString:last].location!=NSNotFound) {
                NSString *full=[output stringByAppendingString:[to substringWithRange:key]];
                if(layoutFlags(full,NULL)&2) {
                    [output setString:full];word=[word stringByAppendingString:last];end++;
                }
            }
        }
        if([output rangeOfCharacterFromSet:alpha.invertedSet].location!=NSNotFound)return nil;
        int flags=layoutFlags(output,NULL);
        BOOL allowed=shortLayoutWord(output,2) || (flags&(live?4:2));
        if(!live && (flags&8)) {
            NSUInteger previous=start;
            while(previous && ([space characterIsMember:[text characterAtIndex:previous-1]] || [text characterAtIndex:previous-1]==','))previous--;
            unichar c=previous?[text characterAtIndex:previous-1]:0;
            allowed=(c>=0x410 && c<=0x44f) || c==0x401 || c==0x451;
        }
        if(!allowed)return nil;
    }
    if(automatic && (word.length<2 || (layoutFlags(word,NULL)&1) ||
        layoutListed(exceptions,word,NO) || layoutListed(exceptions,output,NO) ||
        ([config[@"layoutLearn"] boolValue] && layoutSuppressed(output))))return nil;
    if(live) {
        NSCharacterSet *split=[NSCharacterSet characterSetWithCharactersInString:@",; \r\n\t"];
        for(NSString *s in [exceptions.lowercaseString componentsSeparatedByCharactersInSet:split])
            if([s hasPrefix:word.lowercaseString] || [s hasPrefix:output.lowercaseString])return nil;
        for(NSString *key in shortcuts)if([key hasPrefix:word.lowercaseString])return nil;
    }
    *switchLanguage=YES;
    return [output stringByAppendingString:[text substringFromIndex:end]];
}
static NSString *layoutPlan(NSString *text,BOOL selection,BOOL automatic,NSString *exceptions,NSUInteger *size,BOOL *ru) {
    BOOL change;
    return planLayout(text,selection,automatic?LayoutSpace:LayoutManual,@{@"layoutWords":exceptions},size,ru,&change);
}
static BOOL testLayout(void) {
    NSUInteger n;BOOL ru,change;
    if(![planLayout(@"lf",NO,LayoutLive,@{},&n,&ru,&change) isEqualToString:@"да"] || !change || !ru ||
       ![layoutPlan(@"Lf! ",NO,YES,@"",&n,&ru) isEqualToString:@"Да! "] ||
       ![layoutPlan(@"А vs ",NO,YES,@"",&n,&ru) isEqualToString:@"мы "] ||
       ![layoutPlan(@"[jhjij ",NO,YES,@"",&n,&ru) isEqualToString:@"хорошо "] ||
       ![layoutPlan(@"e;t ",NO,YES,@"",&n,&ru) isEqualToString:@"уже "] ||
       ![layoutPlan(@"pyf. ",NO,YES,@"",&n,&ru) isEqualToString:@"знаю "] ||
       ![layoutPlan(@"lf. ",NO,YES,@"",&n,&ru) isEqualToString:@"да. "] ||
       layoutPlan(@"LF ",NO,YES,@"",&n,&ru) || layoutPlan(@"lf ",NO,YES,@"да",&n,&ru))return NO;
    if(![layoutPlan(@"ns ",NO,YES,@"",&n,&ru) isEqualToString:@"ты "] || !ru || n!=3 ||
       ![layoutPlan(@"Ns? ",NO,YES,@"",&n,&ru) isEqualToString:@"Ты? "] ||
       planLayout(@"ns",NO,LayoutLive,@{},&n,&ru,&change) || layoutPlan(@"NS ",NO,YES,@"",&n,&ru) ||
       layoutPlan(@"ns ",NO,YES,@"ты",&n,&ru) || layoutPlan(@"vs ",NO,YES,@"",&n,&ru))return NO;
    if(!matchesLayout(layoutId(lastLayoutWord(@"раз Прив! ")),@"привет") ||
       matchesLayout(layoutId(@"прив"),@"hello"))return NO;
    if(![planLayout(@"ghbd",NO,LayoutLive,@{},&n,&ru,&change) isEqualToString:@"прив"] || !change || !ru ||
       ![planLayout(@"рудд",NO,LayoutLive,@{},&n,&ru,&change) isEqualToString:@"hell"] || ru ||
       ![planLayout(@"дд ",NO,LayoutSpace,@{@"layoutSnippets":@"дд = Добрый день!"},&n,&ru,&change) isEqualToString:@"Добрый день! "] || change ||
       ![layoutCase(@"пример") isEqualToString:@"Пример"] || ![layoutCase(@"Hello") isEqualToString:@"HELLO"] ||
       ![layoutCase(@"ТЕСТ") isEqualToString:@"тест"] || layoutShortcuts(@"аа = а\nАА = б") ||
       ![layoutPlan(@"ljrevtynfwbz! ",NO,YES,@"",&n,&ru) isEqualToString:@"документация! "])return NO;
    return [layoutPlan(@"Ghbdtn vbh!",YES,NO,@"",&n,&ru) isEqualToString:@"Привет мир!"] && ru &&
           [layoutPlan(@"one Руддщ ",NO,YES,@"",&n,&ru) isEqualToString:@"Hello "] && !ru && n==6 &&
           [layoutPlan(@"one ghbdtn ",NO,YES,@"",&n,&ru) isEqualToString:@"привет "] && ru && n==7 &&
           !layoutPlan(@"ghbdtn ",NO,YES,@"Привет",&n,&ru) && !layoutPlan(@"xyz ",NO,YES,@"",&n,&ru) &&
           !layoutPlan(@"ghbdtn.com ",NO,YES,@"",&n,&ru) && layoutListed(@"Code.app, Telegram",@"code",YES);
}
static id layoutAttribute(AXUIElementRef element,CFStringRef key) {
    CFTypeRef result=NULL;
    if(AXUIElementCopyAttributeValue(element,key,&result)!=kAXErrorSuccess)return nil;
    return CFBridgingRelease(result);
}
static BOOL layoutRange(AXUIElementRef field,CFRange *value) {
    id range=layoutAttribute(field,kAXSelectedTextRangeAttribute);
    return range && CFGetTypeID((__bridge CFTypeRef)range)==AXValueGetTypeID() &&
        AXValueGetValue((__bridge AXValueRef)range,kAXValueCFRangeType,value) && value->location>=0 && value->length>=0;
}
static NSString *layoutRead(AXUIElementRef field,CFRange range) {
    AXValueRef param=AXValueCreate(kAXValueCFRangeType,&range);
    CFTypeRef text=NULL;
    AXError error=AXUIElementCopyParameterizedAttributeValue(field,kAXStringForRangeParameterizedAttribute,param,&text);
    CFRelease(param);
    if(error!=kAXErrorSuccess)return nil;
    id value=CFBridgingRelease(text);
    return [value isKindOfClass:[NSString class]]?value:nil;
}
static BOOL setLayoutRange(AXUIElementRef field,CFRange range) {
    AXValueRef v=AXValueCreate(kAXValueCFRangeType,&range);
    AXError result=AXUIElementSetAttributeValue(field,kAXSelectedTextRangeAttribute,v);
    CFRelease(v);
    return result==kAXErrorSuccess;
}
static void selectLayout(BOOL ru) {
    NSDictionary *filter=@{(__bridge NSString *)kTISPropertyInputSourceIsSelectCapable:@YES,
                           (__bridge NSString *)kTISPropertyInputSourceCategory:(__bridge NSString *)kTISCategoryKeyboardInputSource};
    NSArray *sources=CFBridgingRelease(TISCreateInputSourceList((__bridge CFDictionaryRef)filter,false));
    for(id source in sources) {
        TISInputSourceRef ref=(__bridge TISInputSourceRef)source;
        NSArray *languages=(__bridge NSArray *)TISGetInputSourceProperty(ref,kTISPropertyInputSourceLanguages);
        if([languages containsObject:ru?@"ru":@"en"] && TISSelectInputSource(ref)==noErr)break;
    }
}
static BOOL hasPunto(void) {
    for(NSRunningApplication *p in [[NSWorkspace sharedWorkspace] runningApplications])
        if([p.localizedName.lowercaseString hasPrefix:@"punto"] || [p.bundleIdentifier.lowercaseString containsString:@"puntoswitcher"])return YES;
    return NO;
}
static NSString *replaceLayout(NSDictionary *config,int pid,LayoutMode mode,id changed) {
    BOOL automatic=mode==LayoutSpace || mode==LayoutLive;
    NSRunningApplication *front=[[NSWorkspace sharedWorkspace] frontmostApplication];
    if(pid<=0 || front.processIdentifier!=pid || pid==getpid())return nil;
    if(!AXIsProcessTrusted())return @"Разрешите доступ в «Универсальном доступе» macOS.";
    if(layoutListed(@"Terminal,Терминал,iTerm2,1Password,Bitwarden,KeePassXC",front.localizedName,YES) ||
       layoutListed(config[@"layoutApps"],front.localizedName,YES) ||
       layoutListed(config[@"layoutApps"],front.bundleIdentifier,YES))return @"Приложение в исключениях";
    if(automatic && (hasPunto() || layoutListed(@"Code,Xcode,IntelliJ IDEA,PyCharm",front.localizedName,YES)))return nil;
    NSString *unsupported=@"В этом поле нельзя изменить раскладку";
    __attribute__((objc_precise_lifetime)) id app=CFBridgingRelease(AXUIElementCreateApplication(pid));
    AXUIElementRef target=(__bridge AXUIElementRef)app;
    AXUIElementSetMessagingTimeout(target,0.15);
    __attribute__((objc_precise_lifetime)) id element=layoutAttribute(target,kAXFocusedUIElementAttribute);
    if(!element || (changed && ![element isEqual:changed]))return unsupported;
    AXUIElementRef editor=(__bridge AXUIElementRef)element;
    AXUIElementSetMessagingTimeout(editor,0.15);
    NSString *role=layoutAttribute(editor,kAXRoleAttribute);
    Boolean writable=false;
    CFRange original;
    if(![@[@"AXTextArea",@"AXTextField",@"AXComboBox"] containsObject:role] ||
       [layoutAttribute(editor,kAXSubroleAttribute) isEqualToString:@"AXSecureTextField"] ||
       AXUIElementIsAttributeSettable(editor,kAXSelectedTextAttribute,&writable)!=kAXErrorSuccess || !writable ||
       !layoutRange(editor,&original) || original.length>4096 || (automatic && original.length))return unsupported;
    CFRange range=original;
    if(!original.length) {
        range.length=range.location<64?range.location:64;
        range.location-=range.length;
    }
    NSString *text=layoutRead(editor,range);
    if(mode==LayoutLive) {
        NSString *tail=layoutRead(editor,CFRangeMake(original.location,1));
        if([tail stringByTrimmingCharactersInSet:[NSCharacterSet whitespaceAndNewlineCharacterSet]].length)return nil;
    }
    NSUInteger length;BOOL ru,change;
    NSString *output=planLayout(text,original.length>0,mode,config,&length,&ru,&change);
    if(!output || text.length!=range.length)return @"Выделите текст или поставьте курсор после слова";
    static int manualPID;
    static CFHashCode manualField;
    static NSInteger manualId;
    static double manualTime;
    double age=NSProcessInfo.processInfo.systemUptime-manualTime;
    if(automatic && manualPID==pid && manualField==CFHash(editor) && age<30) {
        if(mode==LayoutSpace)manualPID=0;
        if(age<.24 || matchesLayout(manualId,lastLayoutWord(output)))return nil;
    }
    range.location+=range.length-length;range.length=length;
    BOOL (^stable)(CFRange)=^BOOL(CFRange expected) {
        CFRange now;
        return layoutRange(editor,&now) && now.location==expected.location && now.length==expected.length &&
            [layoutAttribute(target,kAXFocusedUIElementAttribute) isEqual:element] &&
            [[[NSWorkspace sharedWorkspace] frontmostApplication] processIdentifier]==pid;
    };
    if(!stable(original) || (!original.length && !setLayoutRange(editor,range)))return unsupported;
    if(![layoutRead(editor,range) isEqualToString:[text substringFromIndex:text.length-length]] || !stable(range) ||
       AXUIElementSetAttributeValue(editor,kAXSelectedTextAttribute,(__bridge CFStringRef)output)!=kAXErrorSuccess) {
        if(!original.length && stable(range))setLayoutRange(editor,original);
        return unsupported;
    }
    if(!automatic) {
        manualPID=pid;manualField=CFHash(editor);manualTime=NSProcessInfo.processInfo.systemUptime;
        manualId=layoutId(lastLayoutWord(text));
    }
    if([config[@"layoutSound"] boolValue])NSBeep();
    if(!change)return nil;
    if(!original.length && [config[@"layoutLearn"] boolValue])
        learnLayout(automatic?output:[text substringFromIndex:text.length-length],automatic,pid,editor);
    if([[[NSWorkspace sharedWorkspace] frontmostApplication] processIdentifier]==pid)selectLayout(ru);
    return nil;
}
