using System.Collections.Concurrent;
using System.Drawing;
#if WINDOWS
using System.Drawing.Imaging;
#endif
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Human-in-the-loop AWS WAF CAPTCHA detection, Japanese prompt OCR & non-LLM translation,
// and worker wait loop / control-panel refresh helpers.
internal static partial class Program
{
    record CaptchaState(bool Active,string? Step,DateTimeOffset Since,DateTimeOffset Updated,
        string? PromptJa,string? PromptKo,string? TranslateSource,string? OcrError);

    const string CaptchaFile="captcha.json";
    static readonly ConcurrentDictionary<string,(string Text,string Source)> CaptchaTranslateCache=new();
    static readonly HttpClient CaptchaTranslateHttp=CreateCaptchaHttp();
    static readonly string[] CaptchaKeywords=["不正アカウント","選択","パズル","人間","ロボット","確認","認証","CAPTCHA","captcha","Verify","Select"];

    static HttpClient CreateCaptchaHttp()
    {
        var client=new HttpClient { Timeout=TimeSpan.FromSeconds(4) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SekaiMacro/1.0");
        return client;
    }

    static readonly Dictionary<string,string> CaptchaPhrases=new(StringComparer.Ordinal)
    {
        ["人間であることを確認しましょう"]="사람인지 확인해 주세요",
        ["パズルを解いて人間であることを証明してください"]="퍼즐을 풀어 사람임을 인증해 주세요",
        ["不正アカウント対策のため、ご協力をお願いいたします。"]="부정 계정 방지를 위해 협조해 주세요."
    };

    static readonly Dictionary<string,string> CaptchaGlossary=new(StringComparer.Ordinal)
    {
        ["バケツ"]="양동이",["椅子"]="의자",["イス"]="의자",["ベッド"]="침대",
        ["バッグ"]="가방",["かばん"]="가방",["カバン"]="가방",["鞄"]="가방",
        ["帽子"]="모자",["自転車"]="자전거",["バス"]="버스",["車"]="자동차",
        ["自動車"]="자동차",["信号機"]="신호등",["信号灯"]="신호등",["横断歩道"]="횡단보도",
        ["消火栓"]="소화전",["階段"]="계단",["橋"]="다리",["煙突"]="굴뚝",
        ["オートバイ"]="오토바이",["バイク"]="오토바이",["ボート"]="배",["船"]="배",
        ["飛行機"]="비행기",["電車"]="기차",["列車"]="기차",["猫"]="고양이",
        ["犬"]="개",["鳥"]="새",["馬"]="말",["花"]="꽃",
        ["木"]="나무",["ヤシの木"]="야자수",["山"]="산",["カーテン"]="커튼",
        ["時計"]="시계",["テーブル"]="테이블",["机"]="책상",["ソファ"]="소파",
        ["ランプ"]="램프",["テレビ"]="텔레비전",["カップ"]="컵",["マグカップ"]="머그컵",
        ["ボトル"]="병",["瓶"]="병",["傘"]="우산",["靴"]="신발",
        ["メガネ"]="안경",["眼鏡"]="안경",["本"]="책",["鍵"]="열쇠",
        ["はさみ"]="가위",["ハサミ"]="가위",["スプーン"]="숟가락",["フォーク"]="포크",
        ["ナイフ"]="나이프",["皿"]="접시",["フライパン"]="프라이팬",["鍋"]="냄비",
        ["ケーキ"]="케이크",["パン"]="빵",["リンゴ"]="사과",["りんご"]="사과",
        ["バナナ"]="바나나",["オレンジ"]="오렌지",["イチゴ"]="딸기",["いちご"]="딸기",
        ["ピザ"]="피자",["ハンバーガー"]="햄버거",["アイスクリーム"]="아이스크림",
        ["ギター"]="기타",["ピアノ"]="피아노",["カメラ"]="카메라",["電話"]="전화기",
        ["スマートフォン"]="스마트폰",["パソコン"]="컴퓨터",["ノートパソコン"]="노트북",
        ["バックパック"]="배낭",["リュック"]="배낭",["リュックサック"]="배낭",
        ["スーツケース"]="캐리어",["ハンドバッグ"]="핸드백",["ぬいぐるみ"]="인형",
        ["風船"]="풍선",["キャンドル"]="양초",["ろうそく"]="양초",["鏡"]="거울",
        ["タオル"]="수건",["枕"]="베개",["毛布"]="담요",["ベンチ"]="벤치",
        ["ゴミ箱"]="쓰레기통",["ポスト"]="우체통",["郵便ポスト"]="우체통",["テント"]="텐트",
        ["旗"]="깃발",["像"]="동상",["銅像"]="동상",["噴水"]="분수",
        ["プール"]="수영장",["ビーチ"]="해변",["雲"]="구름",["太陽"]="태양",
        ["月"]="달",["星"]="별",["雪だるま"]="눈사람",["プレゼント"]="선물",
        ["トロフィー"]="트로피",["王冠"]="왕관",["ロボット"]="로봇",["ロケット"]="로켓",
        ["はしご"]="사다리",["ハシゴ"]="사다리",["ハンマー"]="망치",["じょうろ"]="물뿌리개",
        ["植木鉢"]="화분",["ほうき"]="빗자루",["バスケット"]="바구니",["かご"]="바구니",
        ["箱"]="상자",["缶"]="캔",["樽"]="통",["クッション"]="쿠션",
        ["浴槽"]="욕조",["バスタブ"]="욕조",["蛇口"]="수도꼭지",["トイレ"]="변기",
        ["トラック"]="트럭",["タクシー"]="택시",["パトカー"]="경찰차",["消防車"]="소방차",
        ["救急車"]="구급차",["トラクター"]="트랙터",["ヘリコプター"]="헬리콥터",
        ["気球"]="열기구",["スクーター"]="스쿠터",["ベビーカー"]="유모차",
        ["車椅子"]="휠체어",["ショッピングカート"]="쇼핑카트",["腕時計"]="손목시계",
        ["指輪"]="반지",["手袋"]="장갑",["靴下"]="양말",["シャツ"]="셔츠",
        ["ジャケット"]="재킷",["ズボン"]="바지",["ドレス"]="드레스",["ベルト"]="벨트",
        ["財布"]="지갑",["ヘッドホン"]="헤드폰",["キーボード"]="키보드",["リモコン"]="리모컨",
        ["冷蔵庫"]="냉장고",["洗濯機"]="세탁기",["掃除機"]="청소기",["扇風機"]="선풍기",
        ["やかん"]="주전자",["ケトル"]="주전자",["歯ブラシ"]="칫솔",["懐中電灯"]="손전등",
        ["鉛筆"]="연필",["電卓"]="계산기",["ボール"]="공",["サッカーボール"]="축구공",
        ["バスケットボール"]="농구공",["スケートボード"]="스케이트보드",["サーフボード"]="서핑보드",
        ["ドラム"]="드럼",["バイオリン"]="바이올린",["メガホン"]="확성기",["ハープ"]="하프"
    };

    static CaptchaState? ReadCaptcha(string artifactsDir)
    {
        try
        {
            var path=Path.Combine(artifactsDir,CaptchaFile);
            if(!File.Exists(path)) return null;
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            var state=JsonSerializer.Deserialize<CaptchaState>(stream);
            return state is { Active: true }?state:null;
        }
        catch { return null; }
    }

    static void WriteCaptcha(string artifactsDir,CaptchaState state)
    {
        try
        {
            Directory.CreateDirectory(artifactsDir);
            var path=Path.Combine(artifactsDir,CaptchaFile);
            var pending=path+".pending";
            File.WriteAllText(pending,JsonSerializer.Serialize(state,JsonOptions),new UTF8Encoding(false));
            File.Move(pending,path,true);
        }
        catch { }
    }

    static void ClearCaptcha(string artifactsDir)
    {
        foreach(var name in new[]{CaptchaFile,CaptchaFile+".pending"})
        {
            try
            {
                var path=Path.Combine(artifactsDir,name);
                if(File.Exists(path)) File.Delete(path);
            }
            catch { }
        }
    }

    static bool IsCoolGrayBackdrop(Color p)=>
        p.R is >=165 and <=225 && p.G is >=165 and <=225 && p.B is >=175 and <=235
        && Math.Abs(p.R-p.G)<=14 && p.B>=p.R-5;

    static bool HasCaptchaModalFrame(Bitmap screen)
    {
        if(screen.Width<960 || screen.Height<540) return false;
        int minR=255,maxR=0,minG=255,maxG=0,minB=255,maxB=0,sumBgR=0,bgCount=0;
        foreach(var x in new[]{30,90,150,810,870,910})
            foreach(var y in new[]{100,270,400})
            {
                var p=screen.GetPixel(x,y);
                if(!IsCoolGrayBackdrop(p)) return false;
                minR=Math.Min(minR,p.R); maxR=Math.Max(maxR,p.R);
                minG=Math.Min(minG,p.G); maxG=Math.Max(maxG,p.G);
                minB=Math.Min(minB,p.B); maxB=Math.Max(maxB,p.B);
                sumBgR+=p.R; bgCount++;
            }
        var spread=Math.Max(maxR-minR,Math.Max(maxG-minG,maxB-minB));
        if(spread>22) return false;
        var bgAvgR=(double)sumBgR/bgCount;

        int sumFrR=0,frCount=0;
        foreach(var x in new[]{196,204,212,748,756,764})
            foreach(var y in new[]{80,180,280,380,440})
            {
                var p=screen.GetPixel(x,y);
                if(p.R<218 || p.G<218 || p.B<224 || Math.Abs(p.R-p.G)>14) return false;
                sumFrR+=p.R; frCount++;
            }
        if((double)sumFrR/frCount-bgAvgR<15) return false;

        int wmWhite=0,wmTotal=0;
        foreach(var x in new[]{223,228,732,737})
            for(var y=60;y<=445;y+=15)
            {
                wmTotal++;
                var p=screen.GetPixel(x,y);
                if(p.R>=242 && p.G>=242 && p.B>=242) wmWhite++;
            }
        if(wmWhite*100<wmTotal*70) return false;

        int cbWhite=0,cbTotal=0;
        for(var x=425;x<=535;x+=5)
            for(var y=480;y<=502;y+=3)
            {
                cbTotal++;
                var p=screen.GetPixel(x,y);
                if(p.R>=240 && p.G>=240 && p.B>=240) cbWhite++;
            }
        if(cbWhite*100<cbTotal*55) return false;

        var cbInk=0;
        for(var x=450;x<=510;x+=2)
            for(var y=482;y<=502;y+=2)
            {
                var p=screen.GetPixel(x,y);
                if(p.R+p.G+p.B<420) cbInk++;
            }
        return cbInk>=8;
    }

    static bool IsCaptchaLoadingBackdrop(Bitmap screen)
    {
        if(screen.Width<960 || screen.Height<540) return false;
        int minR=255,maxR=0,minG=255,maxG=0,minB=255,maxB=0;
        foreach(var x in new[]{40,120,300,480,660,840,910})
            foreach(var y in new[]{80,270,420})
            {
                var p=screen.GetPixel(x,y);
                if(!IsCoolGrayBackdrop(p)) return false;
                minR=Math.Min(minR,p.R); maxR=Math.Max(maxR,p.R);
                minG=Math.Min(minG,p.G); maxG=Math.Max(maxG,p.G);
                minB=Math.Min(minB,p.B); maxB=Math.Max(maxB,p.B);
            }
        return Math.Max(maxR-minR,Math.Max(maxG-minG,maxB-minB))<=20;
    }

    static (bool Found,int TopY,int BottomY) FindCaptchaMintBanner(Bitmap screen)
    {
        int topY=-1,bottomY=-1,rows=0;
        for(var y=48;y<=420;y+=2)
        {
            var mint=0;
            for(var x=236;x<=724;x+=2)
            {
                var p=screen.GetPixel(x,y);
                if(p.G>195 && p.B>175 && p.R<155 && p.G-p.R>65) mint++;
            }
            if(mint>=100)
            {
                if(topY<0) topY=y;
                bottomY=y;
                rows++;
            }
        }
        return rows>=8?(true,topY,bottomY):(false,-1,-1);
    }

    static Rectangle? FindCaptchaPromptRect(Bitmap screen)
    {
        var banner=FindCaptchaMintBanner(screen);
        var scanStart=banner.Found?banner.BottomY+2:50;
        if(scanStart>=448) return null;
        var gridTop=-1;
        var streak=0;
        for(var y=scanStart;y<=450;y+=2)
        {
            var nonWhite=0;
            for(var x=230;x<=730;x+=2)
            {
                var p=screen.GetPixel(x,y);
                if(p.R<240 || p.G<240 || p.B<240) nonWhite++;
            }
            if(nonWhite>=170)
            {
                if(++streak>=3) { gridTop=y-4; break; }
            }
            else streak=0;
        }
        if(gridTop>=0)
        {
            var h=gridTop-scanStart;
            if(h<18) return null;
            return new Rectangle(224,scanStart,512,Math.Min(h,120));
        }
        if(banner.Found)
            return new Rectangle(224,scanStart,512,Math.Min(150,452-scanStart));
        return null;
    }

    static long PromptRegionFingerprint(Bitmap screen,Rectangle rect)
    {
        unchecked
        {
            long hash=17;
            var right=Math.Min(screen.Width,rect.Right);
            var bottom=Math.Min(screen.Height,rect.Bottom);
            for(var y=rect.Top;y<bottom;y+=3)
                for(var x=rect.Left;x<right;x+=6)
                {
                    var p=screen.GetPixel(x,y);
                    var lum=(p.R+p.G+p.B)/16;
                    hash=hash*31+lum;
                }
            return hash;
        }
    }

    static async Task<string> OcrRegionLines(Bitmap screen,Rectangle region,string outputPath,int scale=2)
    {
        var clamped=Rectangle.Intersect(region,new Rectangle(0,0,screen.Width,screen.Height));
        if(clamped.Width<=0 || clamped.Height<=0) return "";
        var dir=Path.GetDirectoryName(outputPath);
        if(!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
#if WINDOWS
        using var crop=screen.Clone(clamped,PixelFormat.Format24bppRgb);
        using var enlarged=new Bitmap(crop.Width*scale,crop.Height*scale);
        using(var graphics=Graphics.FromImage(enlarged))
        {
            graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(crop,0,0,enlarged.Width,enlarged.Height);
        }
        enlarged.Save(outputPath,ImageFormat.Png);
        return (await Ocr(outputPath)).Trim();
#else
        using var crop=screen.Clone(clamped,PixelFormat.Format24bppRgb);
        crop.Save(outputPath,ImageFormat.Png);
        return (await Ocr(outputPath,scale)).Trim();
#endif
    }

    static async Task<bool> IsCaptchaScreen(Bitmap screen,string? ocrTempPath=null)
    {
        if(!HasCaptchaModalFrame(screen)) return false;
        if(FindCaptchaMintBanner(screen).Found) return true;
        try
        {
            var path=ocrTempPath??Path.Combine("artifacts","captcha-ocr.png");
            var text=await OcrRegionLines(screen,new Rectangle(220,48,520,180),path,2);
            return CaptchaKeywords.Any(k=>text.Contains(k,StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    static async Task<(string? PromptJa,string? OcrError)> ExtractCaptchaPromptJa(Bitmap screen,string outputPath)
    {
        var rect=FindCaptchaPromptRect(screen);
        if(rect is not { } r) return (null,null);
        try
        {
            var raw=await OcrRegionLines(screen,r,outputPath,2);
            var lines=raw.Split(['\r','\n'],StringSplitOptions.RemoveEmptyEntries)
                .Select(l=>Regex.Replace(l.Trim(),@"\s+"," "))
                .Where(l=>l.Length>=2 && !l.Contains("不正アカウント") && !l.Contains("ご協力をお願い"))
                .ToList();
            if(lines.Count==0) return (null,null);
            return (string.Join(" ",lines),null);
        }
        catch(Exception ex)
        {
            return (null,ex.Message);
        }
    }

    static string CaptchaTargetLang=>Language=="ja"?"ja":Language=="en"?"en":"ko";

    static async Task<(string Translated,string Source)> TranslateCaptchaPrompt(string promptJa,string targetLang="ko")
    {
        var normalized=Regex.Replace(promptJa.Trim(),@"\s+"," ");
        if(normalized.Length==0) return ("","empty");
        if(targetLang=="ja") return (normalized,"original");
        var cacheKey=$"{targetLang}:{normalized}";
        if(CaptchaTranslateCache.TryGetValue(cacheKey,out var cached)) return cached;

        if(targetLang=="ko")
        {
            if(CaptchaPhrases.TryGetValue(normalized,out var phraseKo))
            {
                var res=(phraseKo,"glossary");
                CaptchaTranslateCache[cacheKey]=res;
                return res;
            }
            var m=Regex.Match(normalized,@"^(?:すべての\s*(.+?)\s*を選択|(.+?)\s*をすべて選択)(?:してください)?[。.]?$");
            if(m.Success)
            {
                var noun=Regex.Replace((m.Groups[1].Success?m.Groups[1].Value:m.Groups[2].Value).Trim(),@"\s+","");
                if(CaptchaGlossary.TryGetValue(noun,out var koNoun))
                {
                    var res=($"모든 {koNoun} 선택","glossary");
                    CaptchaTranslateCache[cacheKey]=res;
                    return res;
                }
            }
        }

        try
        {
            var url=$"https://translate.googleapis.com/translate_a/single?client=gtx&sl=ja&tl={Uri.EscapeDataString(targetLang)}&dt=t&q={Uri.EscapeDataString(normalized)}";
            var json=await CaptchaTranslateHttp.GetStringAsync(url);
            using var doc=JsonDocument.Parse(json);
            if(doc.RootElement.ValueKind==JsonValueKind.Array && doc.RootElement.GetArrayLength()>0 && doc.RootElement[0].ValueKind==JsonValueKind.Array)
            {
                var sb=new StringBuilder();
                foreach(var seg in doc.RootElement[0].EnumerateArray())
                    if(seg.ValueKind==JsonValueKind.Array && seg.GetArrayLength()>0 && seg[0].ValueKind==JsonValueKind.String)
                        sb.Append(seg[0].GetString());
                var translated=sb.ToString().Trim();
                if(translated.Length>0)
                {
                    var res=(translated,"google");
                    CaptchaTranslateCache[cacheKey]=res;
                    return res;
                }
            }
        }
        catch { }

        try
        {
            var url=$"https://api.mymemory.translated.net/get?q={Uri.EscapeDataString(normalized)}&langpair=ja|{Uri.EscapeDataString(targetLang)}";
            var json=await CaptchaTranslateHttp.GetStringAsync(url);
            using var doc=JsonDocument.Parse(json);
            if(doc.RootElement.TryGetProperty("responseData",out var rd)
                && rd.TryGetProperty("translatedText",out var tt)
                && tt.GetString() is { Length: >0 } translated)
            {
                translated=translated.Trim();
                var res=(translated,"mymemory");
                CaptchaTranslateCache[cacheKey]=res;
                return res;
            }
        }
        catch { }

        if(targetLang=="ko")
        {
            var m=Regex.Match(normalized,@"^(?:すべての\s*(.+?)\s*を選択|(.+?)\s*をすべて選択)(?:してください)?[。.]?$");
            if(m.Success)
            {
                var noun=Regex.Replace((m.Groups[1].Success?m.Groups[1].Value:m.Groups[2].Value).Trim(),@"\s+","");
                foreach(var (ja,ko) in CaptchaGlossary.OrderByDescending(kv=>kv.Key.Length))
                    if(noun.Contains(ja,StringComparison.Ordinal))
                        return ($"모든 {noun.Replace(ja,ko)} 선택","glossary-partial");
                return ($"모든 {noun} 선택","raw-pattern");
            }
        }
        return (normalized,"raw");
    }

    static async Task WaitForManualCaptcha(string stepName)
    {
        var since=DateTimeOffset.Now;
        var ocrPath=Path.Combine("artifacts","captcha-ocr.png");
        string? promptJa=null,promptKo=null,translateSource=null,ocrError=null;
        long? lastFp=null;
        var clearSteps=LoadSteps().Where(s=>s.Name is "tutorial-download" or "terms-agree" or "movie-skip" or "story-menu" or "default-name" or "title-start").ToList();
        await SaveCheckpoint(stepName,"awaiting-captcha");
        try
        {
            using(var initial=LoadCurrentScreen())
            {
                if(FindCaptchaPromptRect(initial) is { } r)
                {
                    lastFp=PromptRegionFingerprint(initial,r);
                    (promptJa,ocrError)=await ExtractCaptchaPromptJa(initial,ocrPath);
                    if(!string.IsNullOrEmpty(promptJa))
                        (promptKo,translateSource)=await TranslateCaptchaPrompt(promptJa,CaptchaTargetLang);
                }
            }
            WriteCaptcha("artifacts",new CaptchaState(true,stepName,since,DateTimeOffset.Now,promptJa,promptKo,translateSource,ocrError));
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] CAPTCHA detected at {stepName}; waiting for manual completion in web UI.{(string.IsNullOrEmpty(promptJa)?"":$" Prompt: {promptJa} => {promptKo}")}");

            var absentFrames=0;
            while(true)
            {
                if(StopRequested || File.Exists("artifacts/macro.stop")) throw new OperationCanceledException("Stopped while awaiting CAPTCHA.");
                await Task.Delay(750);
                await Guard();
                await Snapshot(quiet:true);
                using var screen=LoadCurrentScreen();
                var stillModal=HasCaptchaModalFrame(screen) && !clearSteps.Any(s=>Matches(screen,s));
                if(!stillModal)
                {
                    if(++absentFrames>=2) break;
                    continue;
                }
                absentFrames=0;
                if(FindCaptchaPromptRect(screen) is { } rect)
                {
                    var fp=PromptRegionFingerprint(screen,rect);
                    if(lastFp!=fp || string.IsNullOrEmpty(promptJa))
                    {
                        lastFp=fp;
                        var (nextJa,nextErr)=await ExtractCaptchaPromptJa(screen,ocrPath);
                        if(!string.IsNullOrEmpty(nextJa) && nextJa!=promptJa)
                        {
                            promptJa=nextJa;
                            ocrError=nextErr;
                            (promptKo,translateSource)=await TranslateCaptchaPrompt(promptJa,CaptchaTargetLang);
                            WriteCaptcha("artifacts",new CaptchaState(true,stepName,since,DateTimeOffset.Now,promptJa,promptKo,translateSource,ocrError));
                            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] CAPTCHA prompt updated: {promptJa} => {promptKo}");
                        }
                        else if(nextErr!=null && nextErr!=ocrError && string.IsNullOrEmpty(promptJa))
                        {
                            ocrError=nextErr;
                            WriteCaptcha("artifacts",new CaptchaState(true,stepName,since,DateTimeOffset.Now,promptJa,promptKo,translateSource,ocrError));
                        }
                    }
                }
            }
        }
        finally
        {
            ClearCaptcha("artifacts");
        }
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] CAPTCHA cleared; resuming {stepName}.");
        await SaveCheckpoint(stepName,"waiting");
    }

    static async Task<object> RefreshCaptchaForInstance(int instance)
    {
        var bytes=await CaptureScreen(instance,false);
        using var stream=new MemoryStream(bytes);
        using var screen=new Bitmap(stream);
        var modalVisible=HasCaptchaModalFrame(screen);
        var dir=ArtifactsDir(instance);
        var existing=ReadCaptcha(dir);
        var promptJa=existing?.PromptJa;
        var promptKo=existing?.PromptKo;
        var translateSource=existing?.TranslateSource;
        string? ocrError=existing?.OcrError;
        var ocrPath=Path.Combine(dir,"captcha-ocr-panel.png");
        if(modalVisible)
        {
            var (freshJa,freshErr)=await ExtractCaptchaPromptJa(screen,ocrPath);
            if(!string.IsNullOrEmpty(freshJa))
            {
                promptJa=freshJa;
                ocrError=freshErr;
                (promptKo,translateSource)=await TranslateCaptchaPrompt(promptJa,CaptchaTargetLang);
            }
            else if(freshErr!=null)
            {
                ocrError=freshErr;
            }
            if(IsWorkerRunning(instance) && existing is { Active: true })
                WriteCaptcha(dir,existing with { Updated=DateTimeOffset.Now,PromptJa=promptJa,PromptKo=promptKo,TranslateSource=translateSource,OcrError=ocrError });
        }
        return new { Active=IsWorkerRunning(instance) && existing is { Active: true },ModalVisible=modalVisible,PromptJa=promptJa,PromptKo=promptKo,TranslateSource=translateSource,OcrError=ocrError };
    }

    static async Task VerifyCaptcha(string imagePath,string? extraArg=null)
    {
        using var shot=new Bitmap(imagePath);
        var frame=HasCaptchaModalFrame(shot);
        var banner=FindCaptchaMintBanner(shot);
        var rect=FindCaptchaPromptRect(shot);
        var ocrPath=Path.Combine("artifacts","captcha-ocr-check.png");
        var isCaptcha=await IsCaptchaScreen(shot,ocrPath);
        string? promptJa=null,promptKo=null,source=null,ocrError=null;
        if(frame)
        {
            (promptJa,ocrError)=await ExtractCaptchaPromptJa(shot,ocrPath);
            if(!string.IsNullOrEmpty(promptJa))
                (promptKo,source)=await TranslateCaptchaPrompt(promptJa,"ko");
        }
        Console.WriteLine($"Frame={frame}, MintBanner={banner.Found} ({banner.TopY}..{banner.BottomY}), PromptRect={rect?.ToString()??"null"}, IsCaptcha={isCaptcha}");
        Console.WriteLine($"PromptJa={promptJa??"(none)"}, PromptKo={promptKo??"(none)"}, Source={source??"(none)"}, OcrError={ocrError??"(none)"}");
        if(extraArg=="--test-api")
        {
            var (apiKo,apiSrc)=await TranslateCaptchaPrompt("すべての煙突のない家を選択","ko");
            Console.WriteLine($"ApiTest: すべての煙突のない家を選択 => {apiKo} ({apiSrc})");
        }
    }
}
