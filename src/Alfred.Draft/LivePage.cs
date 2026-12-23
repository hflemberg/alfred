using System.Net;

// The frame of every live page, taken from design/index.html: navigation rail, heading, panels and tables.
// The content security policy allows no script or outside asset, so this is the one inline style block.
public static class LivePage
{
    public const string Home = "Egne data", Bank = "Konti", Receipts = "Kvitteringer";

    static readonly (string Name, string Path, string Icon)[] Rail =
    [
        (Home, "/live", "M3 3H10V10H3ZM14 3H21V10H14ZM3 14H10V21H3ZM14 14H21V21H14Z"),
        (Bank, "/live/bank", "M2 9L12 3 22 9ZM5 12V18M12 12V18M19 12V18M3 21H21"),
        (Receipts, "/live/receipts", "M5 2L8 4 12 2 16 4 19 2V22L16 20 12 22 8 20 5 22ZM8 8H16M8 12H16M8 16H13"),
        ("Demo", "/", "M3 10L12 3 21 10V21H15V14H9V21H3Z")
    ];

    // The body is markup. The heading is text and is encoded here.
    public static string Render(string current, string body, string? heading = null)
    {
        var links = string.Concat(Rail.Select(item =>
            $"<a href='{item.Path}' aria-label='{item.Name}' title='{item.Name}'{(item.Name == current ? " aria-current=page" : "")}>"
            + $"<svg viewBox='0 0 24 24' aria-hidden=true><path d='{item.Icon}'/></svg><span>{item.Name}</span></a>"));
        return "<!doctype html><html lang=\"da\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
            + $"<title>{current} · Alfred</title>" + Style
            + $"<aside><nav aria-label='Hovedmenu'>{links}</nav></aside><main><div class=title>"
            + (current == Home ? "" : "<small>EGNE DATA</small>")
            + $"<h1>{WebUtility.HtmlEncode(heading ?? current)}</h1></div>" + body + "</main></html>";
    }

    public static string Hub(string notice) => Render(Home,
        "<p class=lead>Her ser du kun oplysninger fra dine forbindelser. Demoens eksempler vises separat.</p>" + notice +
        "<nav class=hub aria-label='Forbindelser'>" +
        "<a href=\"/live/bank\"><strong>Bank</strong><span>Åbn din bankforbindelse via Enable Banking.</span></a>" +
        "<a href=\"/live/receipts\"><strong>Kvitteringer</strong><span>Se billeder fra din mappe på Google Drive.</span></a></nav>");

    const string Style = """
        <style>
        *{box-sizing:border-box}
        body{margin:0;padding-left:66px;min-height:100vh;background:linear-gradient(90deg,#11294e 66px,#f1f5fc 66px);color:#142c52;font:15px/1.45 system-ui,sans-serif;overflow-wrap:anywhere}
        aside{position:fixed;inset:0 auto 0 0;width:66px;overflow:auto;z-index:2;padding:12px 9px;background:#11294e;color:white}
        aside nav{display:grid;gap:6px;margin-top:72px}
        aside a{display:flex;align-items:center;gap:15px;height:46px;padding:0 13px;border-radius:6px;color:white;font-weight:550;font-size:14px;text-decoration:none}
        aside a:hover,aside a[aria-current]{background:#285dc3}
        aside a:focus-visible{outline:2px solid white;outline-offset:-2px}
        aside svg{width:22px;height:22px;flex:none;fill:none;stroke:currentColor;stroke-width:1.75;stroke-linejoin:round;stroke-linecap:round}
        aside span{display:none;white-space:nowrap}
        aside:has(:focus-visible){width:190px}
        aside:has(:focus-visible) span{display:inline}
        @media(hover:hover){aside:hover{width:190px}aside:hover span{display:inline}}
        main{max-width:1080px;margin:auto;padding:0 3% 36px}
        .title{margin:32px 0 23px}
        h1{margin:0;font-size:clamp(28px,4vw,44px);line-height:1.2;letter-spacing:-1.2px;font-weight:550}
        h2{margin:20px 0 8px;font-size:17px;font-weight:600;letter-spacing:-.4px}
        small{font-size:12px;color:#536988}
        p{margin:0 0 12px}
        a{color:#174eae;text-underline-offset:3px}
        time{white-space:nowrap}
        .panel,.source{border-radius:9px;margin-bottom:16px}
        .panel{background:white;padding:18px}
        .panel>h2:first-child{margin-top:0}
        .panel>:last-child,.source>:last-child{margin-bottom:0}
        .source{background:#dfeafa;padding:14px;font-size:14px}
        .lead{color:#465f79}
        button,.back{display:inline-block;min-height:40px;padding:9px 14px;border:0;border-radius:6px;background:#e1eaff;color:#164796;font:550 13px/1.6 system-ui,sans-serif;cursor:pointer;text-decoration:none}
        button{min-height:44px}
        button:hover,.back:hover{background:#285dc3;color:white}
        button.primary{background:#2159b6;color:white}
        .back{margin-bottom:16px}
        .actions{display:flex;flex-wrap:wrap;align-items:center;gap:10px 18px}
        label{display:block;font-size:13px;font-weight:550}
        input,select{width:100%;margin-top:5px;padding:11px;border:1px solid #daded6;border-radius:5px;background:#f1f5fc;color:inherit;font:400 14px system-ui,sans-serif}
        .fields{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(150px,100%),1fr));gap:10px;margin-bottom:14px}
        .fields.one{margin-bottom:10px;grid-template-columns:minmax(0,1fr)}
        .connect select{max-width:420px;display:block;margin-bottom:12px}
        label.check{display:flex;gap:10px;align-items:start;margin-bottom:12px;font-size:14px}
        label.check input{width:20px;height:20px;flex:none;margin:0}
        [role=alert],[role=status]{margin-bottom:16px;padding:12px 16px;border-radius:9px;background:#fff0d6;color:#6d4409}
        [role=alert] form,[role=status] form{margin-top:8px}
        .table{overflow-x:auto;margin-bottom:16px;border-radius:9px;background:white}
        table{width:100%;border-collapse:collapse;font-size:14px;text-align:left;font-variant-numeric:tabular-nums}
        th,td{padding:12px;border-bottom:1px solid #e1e9fa;text-align:left;vertical-align:top}
        th{background:#e6effc;font-size:13px}
        tr>.num{text-align:right}
        td.num,td.date{overflow-wrap:normal;white-space:nowrap}
        .state{display:inline-block;padding:3px 9px;border-radius:6px;background:#dff4ef;color:#125948;font-size:12px;font-weight:550}
        .state.wait{background:#edf1fa;color:#435880}
        .state.review{background:#fff0d6;color:#80500c}
        .accounts{list-style:none;margin:0 0 16px;padding:6px;border-radius:9px;background:white}
        .account{display:flex;flex-wrap:wrap;align-items:center;gap:4px 12px;padding:13px 12px;border-radius:6px;color:inherit;font-weight:550;text-decoration:none}
        a.account:hover,a.account:focus-visible{background:#edf4ff;color:#154cb4}
        a.account{position:relative;padding-right:32px}
        a.account:after{content:'›' / '';position:absolute;right:12px;top:50%;transform:translateY(-50%);font-size:20px;color:#4173cc}
        .account svg{width:22px;height:22px;flex:none;fill:none;stroke:#285dc3;stroke-width:1.7;stroke-linecap:round;stroke-linejoin:round}
        .account .balance{margin-left:auto;text-align:right;font-weight:600}
        .hub,.photos{display:grid;grid-template-columns:repeat(auto-fit,minmax(min(240px,100%),1fr));gap:16px;margin-bottom:16px}
        .hub a,.photos>*{display:block;border-radius:11px;background:white;text-decoration:none}
        .hub a{padding:22px}
        .hub a:hover,.hub a:focus-visible{background:#edf4ff}
        .hub strong{display:block;font-size:19px}
        .hub strong:after{content:'→' / '';float:right}
        .hub span{color:#465f79;font-size:14px}
        .photos{grid-template-columns:repeat(auto-fill,minmax(min(224px,100%),1fr));gap:12px}
        .photos>*{padding:8px}
        .photos img{display:block;width:100%;height:280px;object-fit:contain;margin-bottom:8px;background:#edf3fa}
        .detail{display:grid;grid-template-columns:minmax(0,330px) minmax(0,1fr);gap:20px;align-items:start}
        .detail.read .photo{grid-column:1;grid-row:1}
        .photo img{display:block;width:100%;height:auto;min-height:160px;max-height:70vh;object-fit:contain;margin:0 auto;border-radius:9px;background:#edf3fa}
        dl{display:grid;grid-template-columns:max-content minmax(0,1fr);gap:4px 16px;margin:0 0 12px;align-items:baseline}
        dt{color:#536988}dd{margin:0}
        dd.total{font-size:23px;font-weight:600}
        .tabs{display:flex;flex-wrap:wrap;gap:6px;margin-bottom:16px}
        .tabs a{display:flex;align-items:center;gap:8px;min-height:44px;padding:8px 14px;border-radius:6px;background:white;font-weight:550;text-decoration:none}
        .tabs a[aria-current]{background:#2159b6;color:white}
        .count{min-width:24px;padding:1px 7px;border-radius:12px;background:#e1eaff;color:#164796;font-size:12px;text-align:center}
        ul.photos,ol.photos{list-style:none;padding:0;margin:8px 0 16px;align-items:start}
        .photos li:has(:checked){outline:3px solid #1556c7}
        .photos li p{margin:4px 0;font-size:14px}
        .photos label.check{align-items:center;min-height:44px;margin:0}
        .document{display:grid;place-items:center;height:280px;margin-bottom:8px;background:#edf3fa;font-weight:600}
        .choices{list-style:none;padding:0;margin:0}
        .choices li{margin-bottom:8px}
        details form{margin-top:12px}
        summary{cursor:pointer;font-weight:550;min-height:28px}
        @media(max-width:680px){
        .detail{grid-template-columns:minmax(0,1fr)}
        .detail.read .photo{grid-column:auto;grid-row:auto}
        .panel{padding:14px}
        th,td{padding:9px 6px;font-size:12px}
        .receipts thead{position:absolute;width:1px;height:1px;overflow:hidden;clip-path:inset(50%)}
        .receipts table,.receipts tbody,.receipts tr{display:block}
        .receipts tr{padding:10px 12px;border-bottom:1px solid #e1e9fa}
        .receipts td{display:grid;grid-template-columns:72px minmax(0,1fr);gap:8px;padding:2px 0;border:0;text-align:left;font-size:13px}
        .receipts td:before{content:attr(data-label) / '';color:#536988}
        .receipts td:first-child{display:block;margin-bottom:4px;font-size:14px;font-weight:600}
        .receipts td:first-child:before{content:none}
        .receipts tr>.num{text-align:left}
        }
        </style>
        """;
}
