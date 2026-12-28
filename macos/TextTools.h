// All replacements happen locally, in one pass over the original text.
static NSString *cleanPhrase(NSString *text) {
    NSString *trimmed=[text stringByTrimmingCharactersInSet:[NSCharacterSet whitespaceAndNewlineCharacterSet]];
    return [[trimmed lowercaseString] stringByReplacingOccurrencesOfString:@"\\s+" withString:@" " options:NSRegularExpressionSearch range:NSMakeRange(0,[trimmed length])];
}
static NSString *replaceWords(NSString *text,NSString *rules) {
    if(![rules length])return text;
    NSMutableArray *terms=[NSMutableArray array];
    NSMutableDictionary *replacements=[NSMutableDictionary dictionary];
    for(NSString *line in [rules componentsSeparatedByString:@"\n"]) {
        if(![cleanPhrase(line) length])continue;
        NSRange separator=[line rangeOfString:@"="];
        if(separator.location==NSNotFound)return nil;
        NSString *from=cleanPhrase([line substringToIndex:separator.location]);
        NSString *to=[[line substringFromIndex:separator.location+1] stringByTrimmingCharactersInSet:[NSCharacterSet whitespaceAndNewlineCharacterSet]];
        if(![from length] || ![to length] || replacements[from])return nil;
        replacements[from]=to;
        [terms addObject:from];
    }
    if(![terms count])return text;
    [terms sortUsingComparator:^NSComparisonResult(NSString *a,NSString *b){
        return [a length]>[b length]?NSOrderedAscending:([a length]<[b length]?NSOrderedDescending:NSOrderedSame);
    }];
    NSMutableArray *escaped=[NSMutableArray array];
    for(NSString *term in terms) {
        NSString *literal=[NSRegularExpression escapedPatternForString:term];
        [escaped addObject:[literal stringByReplacingOccurrencesOfString:@" " withString:@"\\s+"]];
    }
    NSString *pattern=[NSString stringWithFormat:@"(?<!\\w)(?:%@)(?!\\w)",[escaped componentsJoinedByString:@"|"]];
    NSRegularExpression *expression=[NSRegularExpression regularExpressionWithPattern:pattern options:NSRegularExpressionCaseInsensitive error:NULL];
    if(!expression)return nil;
    NSMutableString *result=[text mutableCopy];
    NSArray *matches=[expression matchesInString:text options:0 range:NSMakeRange(0,[text length])];
    for(NSTextCheckingResult *hit in [matches reverseObjectEnumerator]) {
        NSRange range=[hit range];
        NSString *word=replacements[cleanPhrase([text substringWithRange:range])];
        if(word)[result replaceCharactersInRange:range withString:word];
    }
    return result;
}

static NSString *apiFailure(NSInteger status) {
    switch(status){
        case 0:return @"Не удалось подключиться к провайдеру.";
        case 200:return @"Модель не вернула текст.";
        case 400:case 422:return @"Проверьте модель и параметры запроса.";
        case 401:return @"Провайдер не принял API-ключ.";
        case 402:return @"Недостаточно средств у провайдера.";
        case 403:return @"Нет доступа к модели или API.";
        case 404:return @"Модель или адрес API не найдены.";
        case 413:return @"Текст слишком длинный.";
        case 429:return @"Превышен лимит запросов. Повторите позже.";
        default:return [NSString stringWithFormat:@"Ошибка провайдера (HTTP %ld).",(long)status];
    }
}

static id readAttribute(AXUIElementRef element,NSString *name) {
    CFTypeRef value=NULL;
    if(!element || AXUIElementCopyAttributeValue(element,(__bridge CFStringRef)name,&value))return nil;
    return (__bridge_transfer id)value;
}
static NSArray *selectedText(int pid) {
    if(pid<=0 || !AXIsProcessTrusted())return nil;
    AXUIElementRef app=AXUIElementCreateApplication(pid);
    if(!app)return nil;
    id field=readAttribute(app,@"AXFocusedUIElement");
    CFRelease(app);
    AXUIElementRef element=(__bridge AXUIElementRef)field;
    if(!field || [readAttribute(element,@"AXSubrole") isEqualToString:@"AXSecureTextField"])return nil;
    id selected=readAttribute(element,@"AXSelectedText");
    if(![selected isKindOfClass:[NSString class]] || ![cleanPhrase(selected) length] || [selected length]>20000)return nil;
    id range=readAttribute(element,@"AXSelectedTextRange");
    return range?@[field,selected,range]:@[field,selected];
}
