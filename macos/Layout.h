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
static NSString *layoutPlan(NSString *text,BOOL selection,BOOL automatic,NSString *exceptions,NSUInteger *size,BOOL *ru) {
    static NSArray *table;
    static NSSet *dictionary;
    if(!table) {
        NSString *path=[[[NSBundle mainBundle] resourcePath] stringByAppendingPathComponent:@"layout.txt"];
        NSString *data=[NSString stringWithContentsOfFile:path encoding:NSUTF8StringEncoding error:NULL];
        table=[[data stringByReplacingOccurrencesOfString:@"\r" withString:@""] componentsSeparatedByString:@"\n"];
        if(table.count>=3)dictionary=[NSSet setWithArray:[table[2] componentsSeparatedByString:@" "]];
    }
    if(!dictionary || !text.length || text.length>4096 || (automatic && (selection || ![text hasSuffix:@" "])))return nil;
    NSUInteger end=text.length,start=0;
    NSCharacterSet *space=[NSCharacterSet whitespaceAndNewlineCharacterSet];
    if(!selection) {
        while(end && ([text characterAtIndex:end-1]==' ' || [text characterAtIndex:end-1]=='\t'))end--;
        start=end;
        while(start && ![space characterIsMember:[text characterAtIndex:start-1]])start--;
        if(start==end || end-start>48 || (!start && text.length>=64))return nil;
    }
    NSString *word=[text substringWithRange:NSMakeRange(start,end-start)];
    NSCharacterSet *upper=[NSCharacterSet uppercaseLetterCharacterSet];
    NSCharacterSet *alpha=[NSCharacterSet letterCharacterSet];
    int balance=0;
    for(NSUInteger i=0;i<word.length;i++) {
        unichar c=[word characterAtIndex:i];
        if(automatic && (![alpha characterIsMember:c] || (i && [upper characterIsMember:c])))return nil;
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
    if(automatic && (word.length<3 || [dictionary containsObject:word.lowercaseString] ||
       ![dictionary containsObject:output.lowercaseString] || layoutListed(exceptions,word,NO) ||
       layoutListed(exceptions,output,NO)))return nil;
    *size=text.length-start;
    return [output stringByAppendingString:[text substringFromIndex:end]];
}
static BOOL testLayout(void) {
    NSUInteger n;BOOL ru;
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
static NSString *replaceLayout(NSDictionary *config,int pid,BOOL automatic) {
    NSRunningApplication *front=[[NSWorkspace sharedWorkspace] frontmostApplication];
    if(pid<=0 || front.processIdentifier!=pid || pid==getpid())return nil;
    if(!AXIsProcessTrusted())return @"Разрешите доступ в «Универсальном доступе» macOS.";
    if(layoutListed(@"Terminal,Терминал,iTerm2,1Password,Bitwarden,KeePassXC",front.localizedName,YES) ||
       layoutListed(config[@"layoutApps"],front.localizedName,YES) ||
       layoutListed(config[@"layoutApps"],front.bundleIdentifier,YES))return @"Приложение в исключениях";
    if(automatic && hasPunto())return nil;
    NSString *unsupported=@"В этом поле нельзя изменить раскладку";
    __attribute__((objc_precise_lifetime)) id app=CFBridgingRelease(AXUIElementCreateApplication(pid));
    AXUIElementRef target=(__bridge AXUIElementRef)app;
    AXUIElementSetMessagingTimeout(target,0.15);
    __attribute__((objc_precise_lifetime)) id element=layoutAttribute(target,kAXFocusedUIElementAttribute);
    if(!element)return unsupported;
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
    NSUInteger length;BOOL ru;
    NSString *output=layoutPlan(text,original.length>0,automatic,config[@"layoutWords"],&length,&ru);
    if(!output || text.length!=range.length)return @"Выделите текст или поставьте курсор после слова";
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
    if([[[NSWorkspace sharedWorkspace] frontmostApplication] processIdentifier]==pid)selectLayout(ru);
    return nil;
}
