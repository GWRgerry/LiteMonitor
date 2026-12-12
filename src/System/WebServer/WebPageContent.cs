namespace LiteMonitor.src.WebServer
{
    public static class WebPageContent
    {
        public static string GetAppIconBase64()
        {
            if (_cachedFaviconBase64 != null) return _cachedFaviconBase64;
            try
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(System.Windows.Forms.Application.ExecutablePath);
                if (icon != null)
                {
                    using var ms = new System.IO.MemoryStream();
                    icon.ToBitmap().Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    _cachedFaviconBase64 = Convert.ToBase64String(ms.ToArray());
                    return _cachedFaviconBase64;
                }
            }
            catch { }
            return ""; 
        }
        private static string _cachedFaviconBase64 = null;

        public const string IndexHtml = @"
<!DOCTYPE html>
<html lang='zh-CN'>
<head>
    <meta charset='UTF-8'>
    <meta name='viewport' content='width=device-width, initial-scale=1.0'>
    {{FAVICON}}
    <title>LiteMonitor WebServer</title>
    <style>
        :root {
            --bg: #09090b;
            --card: #141417;
            --border: #27272a;
            --text-main: #f4f4f5;
            --text-sub: #71717a;
            --radius: 16px;
            
            /* 基础三色 */
            --c-0: #10b981; /* Green */
            --c-1: #f59e0b; /* Orange */
            --c-2: #ef4444; /* Red */
        }

        body { 
            margin: 0; padding: 20px; 
            background: var(--bg); color: var(--text-main); 
            font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif;
        }

        /* --- Header --- */
        .header {
            max-width: 1200px; margin: 0 auto 30px;
            display: flex; justify-content: space-between; align-items: flex-end;
            padding-bottom: 20px; border-bottom: 1px solid var(--border);
            gap: 20px;
        }
        .brand { 
            font-size: 1.6rem; font-weight: 800; letter-spacing: 1px; 
            white-space: nowrap; flex-shrink: 0; line-height: 1;
        }
        .brand span { color: var(--c-0); }
        
        .sys-info { 
            font-family: 'Consolas', monospace; color: var(--text-sub); 
            font-size: 0.9rem; 
            display: flex; gap: 10px; flex-wrap: wrap; justify-content: flex-end;
        }
        .tag { 
            background: #1f1f22; 
            padding: 5px 12px; 
            border-radius: 6px; 
            border: 1px solid #333;
            display: flex; align-items: center; 
            white-space: nowrap; 
        }
        .tag b { color: var(--text-main); margin-right: 6px; opacity: 0.5; font-weight: normal; }

        /* --- Grid --- */
        .dashboard {
            max-width: 1200px; margin: 0 auto;
            display: grid;
            grid-template-columns: repeat(auto-fit, minmax(min(450px, 100%), 1fr));
            gap: 24px;
        }

        /* --- Card --- */
        .card {
            background: var(--card); 
            border: 1px solid var(--border); /* 始终保持基础边框，不再变色 */
            border-radius: var(--radius, 16px); padding: 24px;
            display: flex; flex-direction: column; gap: 20px;
            position: relative; overflow: hidden;
            box-shadow: 0 4px 20px rgba(0,0,0,0.2);
            /* 移除 transition border-color，因为不再改边框 */
        }
        
        /* 顶部彩色条：指示颜色的主要元素 */
        .card::before {
            content: ''; position: absolute; top: 0; left: 0; right: 0; height: 3px;
            background: var(--card-color, var(--border));
            box-shadow: 0 0 15px var(--card-color, transparent);
            opacity: 0.8;
            transition: background var(--t-bg, 0.3s);
        }
        .card-head { 
            font-size: 1.1rem; font-weight: 700; color: var(--text-sub); 
            text-transform: uppercase; letter-spacing: 1px;
        }

        /* --- Layout Standard (CPU/GPU) --- */
        .layout-std { display: flex; gap: 30px; align-items: center; }
        
        .ring-wrap { 
            position: relative; width: 130px; height: 130px; flex-shrink: 0; 
        }
        .ring-container {
            display: flex; flex-direction: column; align-items: center;
            flex-shrink: 0;
        }
        .ring-svg { transform: rotate(-90deg); width: 100%; height: 100%; }
        .ring-bg { fill: none; stroke: #27272a; stroke-width: 3.5; }
        
        .ring-val { 
            fill: none; stroke: var(--item-color, var(--c-0)); 
            stroke-width: 3.5; stroke-linecap: round; 
            transition: stroke-dasharray var(--t-ring, 0.6s) ease; 
        }
        .ring-data { 
            position: absolute; inset: 0; 
            display: flex; flex-direction: column; justify-content: center; align-items: center; 
        }
        .rd-name { 
            font-size: 0.9rem; color: var(--text-sub); margin-top: 8px; 
            font-weight: 600; letter-spacing: 1px;
            text-align: center;
        }
        .rd-val { font-size: 2.2rem; font-weight: 800; line-height: 1; margin-top: 10px;}
        .rd-unit { font-size: 1rem; color: var(--text-sub); margin-top: 2px; }

        .detail-list { flex: 1; display: flex; flex-direction: column; justify-content: center; gap: 10px; }
        .d-row { display: flex; flex-direction: column; gap: 4px; }
        
        .d-info { display: flex; justify-content: space-between; align-items: baseline; }
        .d-lbl { font-size: 1rem; color: var(--text-sub); }
        
        .d-val-box { 
            font-family: 'Consolas', monospace; 
            font-weight: 700; 
            font-size: 1.3rem; 
            color: var(--item-color, #fff);
            white-space: nowrap; /* 增加这一行 */
        }
        .d-unit { font-size: 1rem; color: var(--text-sub); font-weight: normal; margin-left: 2px; }
        
        .d-bar-bg { height: 6px; background: #27272a; border-radius: 3px; overflow: hidden; width: 100%; }
 /* 每核心 CPU 占用条带：与桌面端一致，只画负载彩条，不画轨道底色也不填背景 */
 .d-cores { display: flex; align-items: flex-end; gap: 1px; height: 36px; width: 100%; }
 .d-cores > i { flex: 1 1 0; min-width: 1px; height: 0; border-radius: 1px; transition: height var(--t-bar, 0.4s); }
        .d-bar-fill { height: 100%; width: 0%; border-radius: 3px; transition: width var(--t-bar, 0.4s); background: var(--item-color, var(--c-0)); }

        /* === 曲线图卡片（#626 风格）：左侧历史折线 + 右侧指标行 === */
        /* 只在 cardStyle=chart 时启用；classic 布局完全不受影响。 */
        .layout-chart { display: flex; gap: 18px; align-items: stretch; }
        .chart-box {
            position: relative; flex: 0 0 42%; min-width: 0;
            /* 卡片被指标行撑高时，曲线框最多到 260px，否则左侧会拖出一条空框 */
            min-height: 150px; max-height: 260px;
            border: 1px solid var(--border); border-radius: 10px;
            background: color-mix(in srgb, var(--card) 60%, transparent);
            padding: 8px 8px 22px; overflow: hidden;
        }
        /* 细网格：两条渐变模拟，避免为网格额外建 DOM */
        .chart-grid {
            position: absolute; inset: 0; pointer-events: none; opacity: .5;
            background-image:
                repeating-linear-gradient(to right, rgba(127,127,127,.16) 0 1px, transparent 1px 100%),
                repeating-linear-gradient(to bottom, rgba(127,127,127,.16) 0 1px, transparent 1px 100%);
            background-size: calc(100% / 6) calc(100% / 4);
        }
        .chart-svg { position: relative; width: 100%; height: 100%; display: block; overflow: visible; }
        .chart-line {
            fill: none; stroke: var(--c-0); stroke-width: 1.6; stroke-linejoin: round; stroke-linecap: round;
            filter: drop-shadow(0 0 3px var(--item-color, var(--c-0)));
        }
        .chart-line.is-1 { stroke: var(--c-1); }
        .chart-line.is-2 { stroke: var(--c-2); }
        .chart-fill { fill: var(--c-0); opacity: .10; stroke: none; }
        .chart-cap {
            position: absolute; left: 0; right: 0; bottom: 6px; text-align: center;
            font-size: .72rem; color: var(--text-sub); letter-spacing: .5px;
        }
        .layout-chart .detail-list { flex: 1; min-width: 0; gap: 12px; justify-content: center; }
        /* 曲线图样式下指标行是「标签 + 细下划线 + 数值」 */
        .layout-chart .d-row { gap: 3px; }
        .layout-chart .d-info { align-items: baseline; gap: 10px; min-width: 0; }
        /* 标签必须「不换行 + 不被压缩」：右侧大号数值曾经把标签挤成一字一行（已提交内存 → 已/提/交/内/存） */
        .layout-chart .d-lbl { font-size: .85rem; letter-spacing: .5px; flex: 0 0 auto; white-space: nowrap; }
        .layout-chart .d-val-box { font-size: 1.4rem; font-weight: 800; min-width: 0; }
        .layout-chart .d-unit { font-size: .8rem; }
        .layout-chart .d-bar-bg { height: 2px; background: var(--border); border-radius: 0; }
        .layout-chart .d-bar-fill { border-radius: 0; }
        body[data-density='compact'] .chart-box { padding: 4px 4px 18px; }

        /* --- Layout Big (Net/Disk) --- */
        .layout-big { display: flex; text-align: center; align-items: center; height: 100%; }
        .big-item { flex: 1; display: flex; flex-direction: column; gap: 5px; position: relative; }
        .big-item:first-child::after {
            content: ''; position: absolute; right: 0; top: 10%; bottom: 10%; width: 1px; background: var(--border);
        }
        .big-lbl { font-size: 1rem; color: var(--text-sub); font-weight: 600; }
        .big-val { font-size: 2.6rem; font-weight: 900; line-height: 1.1; font-family: 'Consolas', monospace; color: var(--item-color, #fff); }
        .big-unit { font-size: 1.1rem; color: var(--item-color, var(--text-sub)); font-weight: 700; opacity: 0.8; }

        /* --- Layout Dash (Info) --- */
        .full-width { grid-column: 1 / -1; }
        .layout-dash { 
            display: grid; 
            /* PC端优化：增加最小宽度到 200px，防止内容挤压换行 */
            grid-template-columns: repeat(auto-fill, minmax(200px, 1fr));
            gap: 16px; 
            align-items: stretch;
        }
        .dash-item {
            display: flex; flex-direction: column; 
            background: rgba(255,255,255,0.03); 
            padding: 12px 15px; border-radius: 10px;
            /* 移除固定宽度，交给 Grid 控制 */
            border: 1px solid var(--border);
            overflow: hidden;
        }
        .dash-lbl { font-size: 0.85rem; color: var(--text-sub); margin-bottom: 6px; letter-spacing: 0.5px; }
        .dash-val { 
            /* 字体大小自适应：最小 0.9rem，最大 1.2rem */
            font-size: clamp(0.9rem, 3.5vw, 1.2rem); 
            color: var(--text-main); font-weight: 600; 
            /* ★★★ 修复：DASH 值包含中文，使用微软雅黑优化显示 ★★★ */
            font-family: 'Microsoft YaHei UI', 'Microsoft YaHei', 'Segoe UI', Roboto, sans-serif;
            /* ★★★ 修复：防止数字/单词被强制截断，允许在必要时换行 ★★★ */
            white-space: pre-wrap; 
            word-break: break-word; /* 单词完整时不拆分 */
            overflow-wrap: anywhere; /* 只有长字符串（如IP）放不下才强制拆分 */
            line-height: 1.2;
        }
        /* ★★★ 修复：DASH 监控项变色 (同步主界面) ★★★ */
         .dash-val.is-0 { color: var(--c-0); } /* Normal (Green) */
         .dash-val.is-1 { color: var(--c-1); }
         .dash-val.is-2 { color: var(--c-2); }
         
         /* Auth Modal */
        .modal-overlay { display: none; position: fixed; inset: 0; background: rgba(0,0,0,0.8); z-index: 999; justify-content: center; align-items: center; }
        .modal { background: var(--card); padding: 25px; border-radius: 12px; border: 1px solid var(--border); width: 300px; display: flex; flex-direction: column; gap: 15px; }
        .modal h3 { margin: 0; font-size: 1.2rem; }
        .inp { background: #000; border: 1px solid var(--border); color: #fff; padding: 10px; border-radius: 6px; outline: none; }
        .inp.error { border-color: var(--c-2); animation: shake 0.4s ease-in-out; }
        .btn { background: var(--c-0); border: none; padding: 10px; border-radius: 6px; color: #000; font-weight: bold; cursor: pointer; }
        
        @keyframes shake {
            0%, 100% { transform: translateX(0); }
            25% { transform: translateX(-5px); }
            75% { transform: translateX(5px); }
        }
         
         /* --- Color Definitions --- */

        /* --- Color Definitions --- */
        /* Card Status (Top Bar Color) */
        .cs-0 { --card-color: var(--c-0); }
        .cs-1 { --card-color: var(--c-1); }
        /* 【修复】红色告警使用呼吸灯光效，而不是改边框 */
        .cs-2 { --card-color: var(--c-2); animation: glow-pulse 2s infinite; }
        
        /* Item Status (Values & Bars) */
        .is-0 { --item-color: var(--c-0); }
        .is-1 { --item-color: var(--c-1); }
        .is-2 { --item-color: var(--c-2); }

        /* 【核心修复】呼吸光晕动画：只改变 box-shadow，不改变 border-color */
        @keyframes glow-pulse {
            0% { box-shadow: 0 4px 20px rgba(0,0,0,0.2); }
            50% { box-shadow: 0 0 30px rgba(239, 68, 68, 0.25); } /* 红色柔和光晕 */
            100% { box-shadow: 0 4px 20px rgba(0,0,0,0.2); }
        }

        @media (max-width: 600px) {
            .header { flex-direction: column; align-items: flex-start; gap: 10px; }
            .sys-info { justify-content: flex-start; width: 100%; font-size: 0.8rem; }
            .dashboard { grid-template-columns: 1fr; padding: 10px; }
            
            /* 强制保持左右布局，并缩小圆环比例 */
            .layout-std { flex-direction: row; gap: 15px; align-items: center; }
            .ring-wrap { width: 100px; height: 100px; } /* 手机端缩小圆环 */
            .rd-val { font-size: 1.5rem; }
            .rd-name { font-size: 0.9rem; margin-top: 5px; }
            .ring-container { flex-shrink: 0; }

            /* ★★★ DASH 手机端优化：强制双列 ★★★ */
            .layout-dash {
                /* 强制一行两列，平分宽度，确保至少显示两个 */
                grid-template-columns: repeat(2, 1fr);
                gap: 8px;
            }
            .dash-item {
                padding: 8px 10px; /* 减小内边距 */
            }
            .dash-lbl { font-size: 0.75rem; } /* 稍微缩小标签字体 */
        }

        /* --- 自定义面板 --- */
        #btn-customize { cursor: pointer; }
        .panel-overlay { display: none; position: fixed; inset: 0; background: rgba(0,0,0,0.6); z-index: 1000; justify-content: flex-end; }
        .panel-overlay.show { display: flex; }
        .panel { width: min(460px, 100%); height: 100%; background: var(--card); border-left: 1px solid var(--border); display: flex; flex-direction: column; }
        .panel-head { display: flex; align-items: center; justify-content: space-between; padding: 16px 20px; border-bottom: 1px solid var(--border); }
        .panel-head h3 { margin: 0; font-size: 1.1rem; }
        .panel-close { background: none; border: none; color: var(--text-sub); font-size: 1.5rem; cursor: pointer; line-height: 1; }
        .panel-body { padding: 16px 20px 28px; overflow-y: auto; flex: 1; font-size: 0.88rem; }
        .panel-body h4 { margin: 20px 0 8px; font-size: 0.75rem; text-transform: uppercase; letter-spacing: 0.08em; color: var(--text-sub); }
        .panel-body h4:first-child { margin-top: 0; }
        .p-row { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin: 9px 0; }
        .p-row label { color: var(--text-main); }
        .p-row input[type=color] { width: 44px; height: 26px; border: 1px solid var(--border); background: #000; padding: 0; border-radius: 4px; }
        .p-row select, .p-row input[type=range] { max-width: 180px; }
        .p-row select { background: #000; color: var(--text-main); border: 1px solid var(--border); border-radius: 6px; padding: 4px 6px; }
        .panel textarea { width: 100%; min-height: 92px; box-sizing: border-box; background: #000; color: var(--text-main); border: 1px solid var(--border); border-radius: 6px; padding: 8px; font-family: Consolas, monospace; font-size: 0.78rem; resize: vertical; }
        .item-list { border: 1px solid var(--border); border-radius: 8px; max-height: 220px; overflow-y: auto; }
        .item-row { display: flex; align-items: center; gap: 6px; padding: 5px 8px; border-bottom: 1px solid var(--border); font-size: 0.8rem; }
        .item-row:last-child { border-bottom: none; }
        .item-row .nm { flex: 1; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
        .item-row button { background: #1f1f22; color: var(--text-main); border: 1px solid var(--border); border-radius: 4px; cursor: pointer; font-size: 0.72rem; padding: 1px 6px; }
        .panel-foot { display: flex; gap: 10px; padding: 14px 20px; border-top: 1px solid var(--border); }
        .panel-foot .btn { flex: 1; }
        .btn-ghost { background: transparent; border: 1px solid var(--border); color: var(--text-main); border-radius: 6px; padding: 9px 14px; cursor: pointer; }
        #ui-toast { position: fixed; left: 50%; bottom: 24px; transform: translateX(-50%); background: var(--c-0); color: #000; padding: 8px 16px; border-radius: 8px; font-weight: 700; display: none; z-index: 1100; max-width: 80vw; }
        /* 浅色主题下减弱发光，避免曲线糊成一片 */
        body.theme-light .chart-line { filter: none; }
        body.theme-light .card::before { box-shadow: none; }

        body[data-density='compact'] .card { padding: 14px; }
        body[data-density='compact'] .d-row { margin: 2px 0; }
        body[data-density='compact'] .dash-item { padding: 6px 8px; }
        body.hide-group-title .card-head { display: none; }
        @media (max-width: 768px) {
            .dashboard { grid-template-columns: 1fr !important; }
            /* 窄屏（手机竖屏）卡片本来就是单列，曲线框固定占 38%，数值字号略降 */
            .layout-chart { gap: 12px; }
            .chart-box { flex: 0 0 38%; min-height: 110px; max-height: 170px; }
            .layout-chart .d-lbl { font-size: .78rem; }
            .layout-chart .d-val-box { font-size: 1.15rem; }
            .layout-chart .d-unit { font-size: .72rem; }
        }
        /* 横屏手机：宽而矮。用 max-height 判定，844x390 这类宽度超过 768 的设备也能命中 */
        @media (orientation: landscape) and (max-height: 520px) {
            .dashboard { grid-template-columns: repeat(auto-fit, minmax(320px, 1fr)) !important; }
            .layout-chart { gap: 10px; }
            .chart-box { flex: 0 0 34%; min-height: 84px; max-height: 120px; }
            .layout-chart .detail-list { gap: 6px; }
            .layout-chart .d-val-box { font-size: 1.05rem; }
            .layout-chart .d-unit { font-size: .72rem; }
        }
        /* 手机竖屏（<=600px）：左右并排时「已提交内存 17.8 / 67.8 GB」这类长数值会被卡片右边缘裁掉，
           改成上下堆叠——曲线框占满宽度在上，指标行在下，数值再长也只会换行不会被切。 */
        @media (max-width: 600px) {
            .layout-chart { flex-direction: column; gap: 10px; }
            .chart-box { flex: 0 0 auto; width: 100%; height: 112px; min-height: 112px; max-height: 112px; }
            .layout-chart .detail-list { gap: 8px; }
            .layout-chart .d-val-box { font-size: 1.1rem; overflow-wrap: anywhere; }
            .layout-chart .d-unit { font-size: .74rem; }
        }
    </style>
</head>
<body>

    <div class='header'>
        <div class='brand'><span>⚡</span>Lite<span>Monitor</span></div>
        <div class='sys-info'>
            <div class='tag'><b>IP</b> <span id='sys-ip'>--</span></div>
            <div class='tag'><b>RUNTIME</b> <span id='sys-uptime'>--</span></div>
            <div id='btn-customize' class='tag' style='cursor:pointer' onclick='openCustomize()' title='自定义网页 / Customize'><b>UI</b> <span>⚙</span></div>
            <div id='btn-auth' class='tag' style='cursor:pointer;display:none' onclick='showAuth()' title='输入密码 / Enter Password'><b>AUTH</b> <span>🔒</span></div>
             <div class='tag'>
                <div id='status-dot' style='width:8px; height:8px; border-radius:50%; background:var(--text-sub); margin-right:6px;'></div>
                <span id='status-text' style='font-weight:700; font-size:0.8rem;'>--</span>
            </div>
        </div>
    </div>

    <div class='dashboard' id='board'></div>

    <div id='auth-modal' class='modal-overlay'>
        <div class='modal'>
            <h3>访问密码 / Password</h3>
            <input type='password' id='pwd-input' class='inp' placeholder='输入密码 / Enter Password...' />
            <button class='btn' onclick='savePwd()'>连接 / Connect</button>
        </div>
    </div>

    <div id='custom-overlay' class='panel-overlay' onclick='if(event.target===this)closeCustomize()'>
        <div class='panel'>
            <div class='panel-head'><h3>自定义 / Customize</h3><button class='panel-close' onclick='closeCustomize()'>×</button></div>
            <div class='panel-body'>
                <h4>外观 / Appearance</h4>
                <div class='p-row'><label>主题 / Theme</label><select id='ui-theme'><option value='dark'>深色 / Dark</option><option value='light'>浅色 / Light</option><option value='auto'>跟随主程序 / Follow desktop</option></select></div>
                <div class='p-row'><label>卡片样式 / Card style</label><select id='ui-card-style'><option value='classic'>圆环 + 数值行 / Classic</option><option value='chart'>历史曲线 + 指标行 / Chart</option></select></div>
                <div class='p-row'><label>跟随主程序配色 / Follow desktop colors</label><input type='checkbox' id='ui-follow-theme'></div>
                <div class='p-row'><label>强调色 / Accent</label><input type='color' id='ui-accent'></div>
                <div class='p-row'><label>背景 / Background</label><input type='color' id='ui-bg'></div>
                <div class='p-row'><label>卡片 / Card</label><input type='color' id='ui-card'></div>
                <div class='p-row'><label>边框 / Border</label><input type='color' id='ui-border'></div>
                <div class='p-row'><label>正文 / Text</label><input type='color' id='ui-text-main'></div>
                <div class='p-row'><label>次要文字 / Muted</label><input type='color' id='ui-text-sub'></div>
                <div class='p-row'><label>圆角 / Radius</label><input type='range' id='ui-radius' min='0' max='24' step='1'></div>
                <div class='p-row'><label>密度 / Density</label><select id='ui-density'><option value='normal'>标准 / Normal</option><option value='compact'>紧凑 / Compact</option></select></div>
                <div class='p-row'><label>列数 / Columns</label><select id='ui-columns'><option value='0'>自动 / Auto</option><option value='1'>1</option><option value='2'>2</option><option value='3'>3</option><option value='4'>4</option></select></div>
                <div class='p-row'><label>字号 / Font scale</label><input type='range' id='ui-font-scale' min='85' max='125' step='5'></div>
                <div class='p-row'><label>显示组标题 / Group titles</label><input type='checkbox' id='ui-show-group-title'></div>

                <h4>显示项 / Items</h4>
                <div class='item-list' id='ui-item-list'></div>

                <h4>自定义 CSS / Custom CSS</h4>
                <textarea id='ui-custom-css' placeholder='.card-head { letter-spacing: 2px; }'></textarea>

                <h4>整页 HTML 模板 / Full-page template</h4>
                <div class='p-row' style='justify-content:flex-start; gap:8px; flex-wrap:wrap;'>
                    <button class='btn-ghost' onclick='loadBuiltinTemplate()'>载入内置模板 / Load built-in</button>
                    <button class='btn-ghost' onclick='clearCustomTemplate()'>清空 / Clear</button>
                </div>
                <textarea id='ui-custom-html' placeholder='留空使用内置页面。可用占位符：FAVICON、AUTH_REQUIRED、WEBUI_JSON；数据接口：同源 WebSocket，或 GET /api/snapshot?pwd=...' style='min-height: 150px;'></textarea>
            </div>
            <div class='panel-foot'>
                <button class='btn-ghost' onclick='resetCustomize()'>恢复默认 / Reset</button>
                <button class='btn' onclick='saveCustomize()'>保存 / Save</button>
            </div>
        </div>
    </div>
    <div id='ui-toast'></div>

    <script>
        let pwd = localStorage.getItem('ws_pwd') || '';
        const AUTH_REQUIRED = {{AUTH_REQUIRED}};
        const board = document.getElementById('board');
        
        if (AUTH_REQUIRED) {
            document.getElementById('btn-auth').style.display = 'flex';
            if (!pwd) showAuth();
        }
        
        const cards = {};
        const statusDot = document.getElementById('status-dot');
        const statusText = document.getElementById('status-text');
        let ws = null;
        let reconnectTimer = null;
        
        // ===== 网页自定义 =====
        const UI_DEFAULTS = {
            theme: 'dark', accent: '#10b981', bg: '#09090b', card: '#141417',
            border: '#27272a', textMain: '#f4f4f5', textSub: '#71717a',
            radius: 16, density: 'normal', columns: 0, fontScale: 100,
            cardStyle: 'classic', followDesktopTheme: false,
            showGroupTitle: true, hiddenItems: [], itemOrder: [], customCss: '', customHtml: ''
        };
        const LIGHT_PRESET = {
            accent: '#059669', bg: '#f4f4f5', card: '#ffffff', border: '#d4d4d8',
            textMain: '#18181b', textSub: '#71717a'
        };
        let webui = Object.assign({}, UI_DEFAULTS, {{WEBUI_JSON}} || {});
        let lastItems = [];
        let uiDraft = null;
        let customHtmlLoaded = false;

        // 桌面端主题调色板（服务端在 sys.theme 下发，只在开了「跟随主程序」/ 主题=auto 时才有）
        let desktopTheme = null;
        let themeSig = '';

        function applyWebUi(cfg) {
            cfg = Object.assign({}, UI_DEFAULTS, cfg || {});
            const root = document.documentElement;

            // 跟随主程序配色：用它覆盖用户没动过的颜色。
            // 判定「没动过」= 与内置默认值相同；用户自己挑过的颜色优先级更高，不会被主题覆盖。
            const follow = !!cfg.followDesktopTheme || cfg.theme === 'auto';
            if (follow && desktopTheme) {
                const pick = (userValue, themeValue, dflt) =>
                    (userValue && userValue.toLowerCase() !== dflt.toLowerCase()) ? userValue : themeValue;
                cfg.bg = pick(cfg.bg, desktopTheme.bg, UI_DEFAULTS.bg);
                cfg.card = pick(cfg.card, desktopTheme.card, UI_DEFAULTS.card);
                cfg.border = pick(cfg.border, desktopTheme.border, UI_DEFAULTS.border);
                cfg.textMain = pick(cfg.textMain, desktopTheme.textMain, UI_DEFAULTS.textMain);
                cfg.textSub = pick(cfg.textSub, desktopTheme.textSub, UI_DEFAULTS.textSub);
                cfg.accent = pick(cfg.accent, desktopTheme.accent, UI_DEFAULTS.accent);
            }
            // desktopTheme 在首帧到达前是 null（applyWebUi 在 connect() 之前就会先跑一次），
            // 这里必须判空，否则整段脚本在初始化阶段抛 TypeError，后续 connect() 根本不会执行。
            document.body.classList.toggle('theme-light', follow && !!(desktopTheme && desktopTheme.light));
            document.body.dataset.cardStyle = cfg.cardStyle === 'chart' ? 'chart' : 'classic';

            root.style.setProperty('--bg', cfg.bg);
            root.style.setProperty('--card', cfg.card);
            root.style.setProperty('--border', cfg.border);
            root.style.setProperty('--text-main', cfg.textMain);
            root.style.setProperty('--text-sub', cfg.textSub);
            root.style.setProperty('--c-0', cfg.accent);
            root.style.setProperty('--radius', Math.round(cfg.radius) + 'px');
            document.body.dataset.density = cfg.density === 'compact' ? 'compact' : 'normal';
            document.body.classList.toggle('hide-group-title', !cfg.showGroupTitle);
            root.style.fontSize = (16 * (cfg.fontScale / 100)) + 'px';

            let colStyle = document.getElementById('ui-column-style');
            if (!colStyle) { colStyle = document.createElement('style'); colStyle.id = 'ui-column-style'; document.head.appendChild(colStyle); }
            const cols = parseInt(cfg.columns, 10) || 0;
            colStyle.textContent = cols > 0 ? '.dashboard { grid-template-columns: repeat(' + cols + ', minmax(0, 1fr)) !important; }' : '';

            let cssStyle = document.getElementById('custom-css-style');
            if (!cssStyle) { cssStyle = document.createElement('style'); cssStyle.id = 'custom-css-style'; document.head.appendChild(cssStyle); }
            cssStyle.textContent = cfg.customCss || '';
        }

        function uiFilter(items) {
            const hidden = {};
            (webui.hiddenItems || []).forEach(k => { hidden[k] = true; });
            const order = {};
            (webui.itemOrder || []).forEach((k, i) => { if (order[k] === undefined) order[k] = i; });
            const rank = k => order[k] === undefined ? 1e6 : order[k];
            return items.filter(i => !hidden[i.k]).sort((a, b) => a.gid === b.gid ? rank(a.k) - rank(b.k) : 0);
        }

        function refreshBoard() {
            for (const k in cards) delete cards[k];
            board.innerHTML = '';
            if (lastItems.length) render(lastItems);
        }

        function toast(msg, isError) {
            const el = document.getElementById('ui-toast');
            el.innerText = msg;
            el.style.background = isError ? 'var(--c-2)' : 'var(--c-0)';
            el.style.color = isError ? '#fff' : '#000';
            el.style.display = 'block';
            clearTimeout(toast._timer);
            toast._timer = setTimeout(() => { el.style.display = 'none'; }, 2800);
        }

        async function openCustomize() {
            uiDraft = Object.assign({}, webui, {
                hiddenItems: (webui.hiddenItems || []).slice(),
                itemOrder: (webui.itemOrder || []).slice()
            });
            fillCustomForm();
            document.getElementById('custom-overlay').classList.add('show');

            // 首页不内嵌整页模板（避免占位符回显与体积翻倍），打开面板时再取完整配置。
            try {
                const url = '/api/webui' + (pwd ? '?pwd=' + encodeURIComponent(pwd) : '');
                const res = await fetch(url);
                const data = await res.json();
                if (res.ok && data.ok && data.ui) {
                    webui = Object.assign({}, UI_DEFAULTS, data.ui);
                    customHtmlLoaded = true;
                    uiDraft = Object.assign({}, webui, {
                        hiddenItems: (webui.hiddenItems || []).slice(),
                        itemOrder: (webui.itemOrder || []).slice()
                    });
                    fillCustomForm();
                }
            } catch (e) {
                console.error(e);
            }
        }

        function closeCustomize() {
            document.getElementById('custom-overlay').classList.remove('show');
        }

        function fillCustomForm() {
            const d = uiDraft;
            document.getElementById('ui-theme').value = d.theme === 'light' ? 'light' : (d.theme === 'auto' ? 'auto' : 'dark');
            document.getElementById('ui-card-style').value = d.cardStyle === 'chart' ? 'chart' : 'classic';
            document.getElementById('ui-follow-theme').checked = !!d.followDesktopTheme;
            document.getElementById('ui-accent').value = d.accent;
            document.getElementById('ui-bg').value = d.bg;
            document.getElementById('ui-card').value = d.card;
            document.getElementById('ui-border').value = d.border;
            document.getElementById('ui-text-main').value = d.textMain;
            document.getElementById('ui-text-sub').value = d.textSub;
            document.getElementById('ui-radius').value = d.radius;
            document.getElementById('ui-density').value = d.density === 'compact' ? 'compact' : 'normal';
            document.getElementById('ui-columns').value = String(d.columns);
            document.getElementById('ui-font-scale').value = d.fontScale;
            document.getElementById('ui-show-group-title').checked = !!d.showGroupTitle;
            document.getElementById('ui-custom-css').value = d.customCss || '';
            document.getElementById('ui-custom-html').value = d.customHtml || '';
            buildItemList();
        }

        function buildItemList() {
            const box = document.getElementById('ui-item-list');
            box.innerHTML = '';
            const source = (lastItems || []).slice();
            const order = {};
            (uiDraft.itemOrder || []).forEach((k, i) => { if (order[k] === undefined) order[k] = i; });
            source.sort((a, b) => {
                const oa = order[a.k] === undefined ? 1e6 : order[a.k];
                const ob = order[b.k] === undefined ? 1e6 : order[b.k];
                return (oa - ob) || ((a.gidx || 0) - (b.gidx || 0));
            });
            const seen = {};
            let count = 0;
            source.forEach(item => {
                if (seen[item.k]) return;
                seen[item.k] = true;
                count++;
                const row = document.createElement('div');
                row.className = 'item-row';
                const cb = document.createElement('input');
                cb.type = 'checkbox';
                cb.checked = uiDraft.hiddenItems.indexOf(item.k) < 0;
                cb.addEventListener('change', () => toggleHidden(item.k, !cb.checked));
                const nm = document.createElement('span');
                nm.className = 'nm';
                nm.innerText = (item.gn ? item.gn + ' / ' : '') + item.n + ' [' + item.k + ']';
                const up = document.createElement('button');
                up.innerText = '↑';
                up.addEventListener('click', () => moveItem(item.k, -1));
                const down = document.createElement('button');
                down.innerText = '↓';
                down.addEventListener('click', () => moveItem(item.k, 1));
                row.appendChild(cb); row.appendChild(nm); row.appendChild(up); row.appendChild(down);
                box.appendChild(row);
            });
            if (!count) {
                const empty = document.createElement('div');
                empty.className = 'item-row';
                empty.innerText = '暂时没有数据项，连接成功后可用';
                box.appendChild(empty);
            }
        }

        function toggleHidden(key, hidden) {
            const list = uiDraft.hiddenItems;
            const idx = list.indexOf(key);
            if (hidden && idx < 0) list.push(key);
            if (!hidden && idx >= 0) list.splice(idx, 1);
        }

        function moveItem(key, delta) {
            const list = uiDraft.itemOrder.slice();
            (lastItems || []).forEach(i => { if (list.indexOf(i.k) < 0) list.push(i.k); });
            const idx = list.indexOf(key);
            const target = idx + delta;
            if (idx < 0 || target < 0 || target >= list.length) return;
            list.splice(idx, 1);
            list.splice(target, 0, key);
            uiDraft.itemOrder = list;
            buildItemList();
        }

        function collectCustomize() {
            return Object.assign({}, uiDraft, {
                theme: document.getElementById('ui-theme').value,
                cardStyle: document.getElementById('ui-card-style').value,
                followDesktopTheme: document.getElementById('ui-follow-theme').checked,
                accent: document.getElementById('ui-accent').value,
                bg: document.getElementById('ui-bg').value,
                card: document.getElementById('ui-card').value,
                border: document.getElementById('ui-border').value,
                textMain: document.getElementById('ui-text-main').value,
                textSub: document.getElementById('ui-text-sub').value,
                radius: parseInt(document.getElementById('ui-radius').value, 10) || 0,
                density: document.getElementById('ui-density').value,
                columns: parseInt(document.getElementById('ui-columns').value, 10) || 0,
                fontScale: parseInt(document.getElementById('ui-font-scale').value, 10) || 100,
                showGroupTitle: document.getElementById('ui-show-group-title').checked,
                customCss: document.getElementById('ui-custom-css').value,
                customHtml: document.getElementById('ui-custom-html').value
            });
        }

        async function saveCustomize() {
            if (!customHtmlLoaded) {
                toast('无法读取当前模板，请刷新页面或先输入访问密码', true);
                return;
            }
            const cfg = collectCustomize();
            const url = '/api/webui' + (pwd ? '?pwd=' + encodeURIComponent(pwd) : '');
            try {
                const res = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(cfg) });
                const data = await res.json().catch(() => ({}));
                if (!res.ok || !data.ok) { toast('保存失败：' + (data.error || res.status), true); return; }
                webui = Object.assign({}, UI_DEFAULTS, data.ui || cfg);
                applyWebUi(webui);
                refreshBoard();
                closeCustomize();
                toast(cfg.customHtml ? '已保存，刷新页面后使用整页模板' : '已保存 / Saved');
            } catch (e) {
                toast('保存失败：' + e.message, true);
            }
        }

        function resetCustomize() {
            customHtmlLoaded = true;
            uiDraft = Object.assign({}, UI_DEFAULTS, { hiddenItems: [], itemOrder: [] });
            fillCustomForm();
            toast('已恢复默认，点击保存后生效');
        }

        async function loadBuiltinTemplate() {
            try {
                const res = await fetch('/api/webui/template');
                if (!res.ok) { toast('读取内置模板失败', true); return; }
                document.getElementById('ui-custom-html').value = await res.text();
                customHtmlLoaded = true;
                toast('已载入内置模板，可直接编辑');
            } catch (e) {
                toast('读取内置模板失败：' + e.message, true);
            }
        }

        function clearCustomTemplate() {
            customHtmlLoaded = true;
            document.getElementById('ui-custom-html').value = '';
            toast('已清空模板，保存后恢复内置页面');
        }

        document.getElementById('ui-theme').addEventListener('change', e => {
            if (e.target.value !== 'light') return;
            const p = LIGHT_PRESET;
            document.getElementById('ui-accent').value = p.accent;
            document.getElementById('ui-bg').value = p.bg;
            document.getElementById('ui-card').value = p.card;
            document.getElementById('ui-border').value = p.border;
            document.getElementById('ui-text-main').value = p.textMain;
            document.getElementById('ui-text-sub').value = p.textSub;
        });

        applyWebUi(webui);

        function showAuth() {
            const modal = document.getElementById('auth-modal');
            if (modal.style.display === 'flex') return;
            modal.style.display = 'flex';
            const inp = document.getElementById('pwd-input');
            inp.value = pwd;
            inp.classList.remove('error');
            inp.focus();
        }

        async function savePwd() {
            const inp = document.getElementById('pwd-input');
            const newPwd = inp.value;
            
            // 验证密码
            if (AUTH_REQUIRED) {
                try {
                    const res = await fetch('/api/snapshot?pwd=' + encodeURIComponent(newPwd));
                    if (res.status === 401) {
                        // 密码错误：抖动 + 清空
                        inp.classList.remove('error');
                        void inp.offsetWidth; // trigger reflow
                        inp.classList.add('error');
                        inp.value = '';
                        inp.placeholder = '密码错误 / Wrong Password';
                        return;
                    }
                } catch(e) { 
                    console.error(e); 
                }
            }

            pwd = newPwd;
            localStorage.setItem('ws_pwd', pwd);
            document.getElementById('auth-modal').style.display = 'none';
            if (ws) { ws.onclose = null; ws.close(); ws = null; }
            connect();
        }

        document.getElementById('pwd-input').addEventListener('keyup', e => { if (e.key === 'Enter') savePwd(); });

        // ===== 过渡时长跟随推送频率 =====
        // 后端推送间隔由设置页的刷新率决定（100ms~10s）。过渡时长若固定，
        // 高频推送时进度条会一直追不上而出现拖影；这里按实测间隔动态调整，
        // 目标约为间隔的 0.6 倍，并限制在 [0.08s, 0.6s] 之间。
        let lastMsgAt = 0;
        let smoothInterval = 0;

        function syncTransitionTiming() {
            const now = performance.now();
            if (lastMsgAt > 0) {
                const delta = now - lastMsgAt;
                // 忽略异常值与断线重连后的第一次
                if (delta > 20 && delta < 30000) {
                    smoothInterval = smoothInterval > 0 ? smoothInterval * 0.7 + delta * 0.3 : delta;
                    const sec = Math.min(0.6, Math.max(0.08, smoothInterval * 0.6 / 1000)).toFixed(3) + 's';
                    const root = document.documentElement;
                    root.style.setProperty('--t-bar', sec);
                    root.style.setProperty('--t-ring', sec);
                    root.style.setProperty('--t-bg', sec);
                }
            }
            lastMsgAt = now;
        }

        function connect() {
            if (ws) return;
            const protocol = location.protocol === 'https:' ? 'wss://' : 'ws://';
            const qs = pwd ? '?pwd=' + encodeURIComponent(pwd) : '';
            ws = new WebSocket(protocol + location.host + qs);

            ws.onopen = () => {
                statusDot.style.background = 'var(--c-0)';
                statusText.innerText = 'LIVE';
                if (reconnectTimer) { clearInterval(reconnectTimer); reconnectTimer = null; }
            };

            ws.onmessage = (event) => {
                try {
                    const d = JSON.parse(event.data);
                    syncTransitionTiming();
                    if (d.sys) {
                        document.getElementById('sys-ip').innerText = `${d.sys.ip}:${d.sys.port}`;
                        document.getElementById('sys-uptime').innerText = d.sys.uptime;
                        // 桌面端主题变了才重新上色，避免每帧重设 CSS 变量
                        if (d.sys.theme) {
                            const sig = JSON.stringify(d.sys.theme);
                            if (sig !== themeSig) {
                                themeSig = sig;
                                desktopTheme = d.sys.theme;
                                applyWebUi(webui);
                            }
                        }
                    }
                    if (d.items) render(d.items, d.cpuCores);
                } catch(e) { console.error(e); }
            };

            ws.onclose = () => {
                statusDot.style.background = 'var(--c-2)';
                statusText.innerText = 'OFFLINE';
                ws = null;
                
                const handleReconnect = () => {
                    if (!reconnectTimer) reconnectTimer = setInterval(connect, 2000);
                };

                if (AUTH_REQUIRED) {
                    // Check if auth failed
                    fetch('/api/snapshot?pwd=' + encodeURIComponent(pwd))
                        .then(res => { 
                            if (res.status === 401) {
                                showAuth();
                                if (reconnectTimer) { clearInterval(reconnectTimer); reconnectTimer = null; }
                            } else {
                                handleReconnect();
                            }
                        })
                        .catch(() => handleReconnect());
                } else {
                    handleReconnect();
                }
            };

            ws.onerror = () => ws && ws.close();
        }

        // 每核心 CPU 占用条带的配色：与桌面端同源（同一份 CpuCoreGradient 色点）。
        // 关闭渐变时退回三档状态色（--c-0 正常 / --c-1 警告 / --c-2 严重），阈值与桌面端一致。
        function hexToRgb(h) {
            const s = (h || '#000000').replace('#', '');
            return [parseInt(s.substring(0, 2), 16) || 0, parseInt(s.substring(2, 4), 16) || 0, parseInt(s.substring(4, 6), 16) || 0];
        }

        function coreBarColor(pct, cfg) {
            if (!cfg.grad && !(cfg.stops && cfg.stops.length)) {
                return pct >= 90 ? 'var(--c-2)' : (pct >= 80 ? 'var(--c-1)' : 'var(--c-0)');
            }
            if (!cfg.grad) {
                return pct >= 90 ? 'var(--c-2)' : (pct >= 80 ? 'var(--c-1)' : 'var(--c-0)');
            }
            const stops = cfg.stops || [];
            if (!stops.length) return 'var(--c-0)';
            if (stops.length === 1) return stops[0].c;
            if (pct <= stops[0].p) return stops[0].c;
            for (let i = 1; i < stops.length; i++) {
                if (pct <= stops[i].p) {
                    const a = stops[i - 1], b = stops[i];
                    const span = b.p - a.p;
                    const t = span <= 0 ? 0 : (pct - a.p) / span;
                    const ca = hexToRgb(a.c), cb = hexToRgb(b.c);
                    const r = Math.round(ca[0] + (cb[0] - ca[0]) * t);
                    const g = Math.round(ca[1] + (cb[1] - ca[1]) * t);
                    const bl = Math.round(ca[2] + (cb[2] - ca[2]) * t);
                    return 'rgb(' + r + ',' + g + ',' + bl + ')';
                }
            }
            return stops[stops.length - 1].c;
        }

        // 把每核心条带渲染到 CPU 卡片明细列表的首行；关闭开关时把已有条带移除。
        function renderCores(core) {
            const list = document.getElementById('list-CPU');
            if (!list) return;

            const loads = (core && core.loads) ? core.loads : null;
            const canShow = !!(core && loads && loads.length);

            let strip = document.getElementById('d-cores');
            if (!canShow) {
                if (strip) strip.remove();
                return;
            }

            if (!strip) {
                strip = document.createElement('div');
                strip.id = 'd-cores';
                strip.className = 'd-cores';
                list.insertBefore(strip, list.firstChild);
            }

            // 核心数变化时重建子元素
            if (strip.childElementCount !== loads.length) {
                strip.innerHTML = '';
                for (let i = 0; i < loads.length; i++) {
                    const b = document.createElement('i');
                    strip.appendChild(b);
                }
            }

            for (let i = 0; i < loads.length; i++) {
                const el = strip.children[i];
                const pct = Math.min(Math.max(loads[i], 0), 100);
                el.style.height = pct + '%';
                el.style.background = coreBarColor(pct, core);
            }
        }

        // ★★★ 单项自定义三色 ★★★
        // 服务端为每个监控项下发了 cn/cw/cc（正常/警告/严重，hex），空串表示用 CSS 变量 --c-0/1/2。
        // 取值只依赖服务端算好的 sts，前端不重复判断阈值 —— 否则三端会出现两套规则。
        function pickItemColor(item) {
            if (!item || typeof item.sts !== 'number' || item.sts < 0) return '';
            if (item.sts === 2) return item.cc || '';
            if (item.sts === 1) return item.cw || '';
            return item.cn || '';
        }

        // cssVar=true：元素用 var(--item-color) 取色（.is-N 类定义），设自定义属性即可覆盖；
        // cssVar=false：元素直接写死 color（DASH 的 .dash-val.is-N），只能设内联 color。
        function applyItemColor(el, item, directColor) {
            if (!el) return;
            const c = pickItemColor(item);
            if (directColor) {
                el.style.color = c || '';
            } else if (c) {
                el.style.setProperty('--item-color', c);
            } else {
                el.style.removeProperty('--item-color');
            }
        }

        // ===== 历史曲线（#626 卡片样式）=====
        // 只在 chart 样式下用：随每次推送往每个核心指标追加一个点，按固定长度滑动。
        // 关键：曲线只画「负载/使用率」这一条核心指标，其余指标仍在右侧列成行，与 #626 一致。
        const CHART_POINTS = 40;
        const chartHistory = {};   // key -> number[]

        function pushChartPoint(key, value) {
            if (!key || typeof value !== 'number' || !isFinite(value)) return;
            let arr = chartHistory[key];
            if (!arr) { arr = chartHistory[key] = []; }
            arr.push(value);
            if (arr.length > CHART_POINTS) arr.splice(0, arr.length - CHART_POINTS);
        }

        // 把 0..100 的数值序列画成折线 + 渐变填充；宽高用 viewBox 归一化，跟随容器尺寸。
        const CHART_W = 100, CHART_H = 40;
        function buildChartSvg(values, sts) {
            const arr = (values && values.length) ? values : [];
            // 注意：整页在 C# 逐字字符串里，这里只能用单引号，双引号会把外层字符串截断
            if (arr.length < 2) {
                // 点数不够时画一条平线占位，避免卡片高度跳动
                return '<svg class=\'chart-svg\' viewBox=\'0 0 ' + CHART_W + ' ' + CHART_H + '\' preserveAspectRatio=\'none\'>' +
                    '<line x1=\'0\' y1=\'' + (CHART_H - 2) + '\' x2=\'' + CHART_W + '\' y2=\'' + (CHART_H - 2) +
                    '\' stroke=\'currentColor\' stroke-opacity=\'.25\' stroke-width=\'1\' vector-effect=\'non-scaling-stroke\'/></svg>';
            }
            const stepX = CHART_W / (arr.length - 1);
            let pts = '';
            for (let i = 0; i < arr.length; i++) {
                const v = Math.min(Math.max(arr[i], 0), 100);
                const y = CHART_H - (v / 100) * (CHART_H - 2) - 1;
                pts += (i ? ' ' : '') + (i * stepX).toFixed(2) + ',' + y.toFixed(2);
            }
            const fill = '0,' + CHART_H + ' ' + pts + ' ' + CHART_W + ',' + CHART_H;
            const cls = sts === 2 ? 'chart-line is-2' : (sts === 1 ? 'chart-line is-1' : 'chart-line');
            return '<svg class=\'chart-svg\' viewBox=\'0 0 ' + CHART_W + ' ' + CHART_H + '\' preserveAspectRatio=\'none\'>' +
                '<polygon class=\'chart-fill\' points=\'' + fill + '\'/>' +
                '<polyline class=\'' + cls + '\' points=\'' + pts + '\' vector-effect=\'non-scaling-stroke\'/></svg>';
        }

        // 曲线图卡片骨架：左侧图表 + 右侧指标列
        function buildChartLayout(gid, grp) {
            return '<div class=\'layout-chart\'>' +
                '<div class=\'chart-box\' id=\'cb-' + gid + '\'>' +
                    '<div class=\'chart-grid\'></div>' +
                    '<div class=\'chart-plot\' id=\'cp-' + gid + '\' style=\'position:absolute;inset:8px 8px 22px;\'>' +
                        buildChartSvg([], 0) +
                    '</div>' +
                    '<div class=\'chart-cap\' id=\'cc-' + gid + '\'>' + (grp.core ? grp.core.n : '') + '</div>' +
                '</div>' +
                '<div class=\'detail-list\' id=\'list-' + gid + '\'></div>' +
            '</div>';
        }

        function updateChart(gid, core) {
            const plot = document.getElementById('cp-' + gid);
            if (!plot || !core) return;
            pushChartPoint(core.k, core.pct);
            const vals = chartHistory[core.k] || [];
            const svg = buildChartSvg(vals, core.sts);
            if (plot._last !== svg) { plot.innerHTML = svg; plot._last = svg; }
            const cap = document.getElementById('cc-' + gid);
            if (cap && cap.innerText !== core.n) cap.innerText = core.n;
        }

        function render(items, coreData) {
            lastItems = items;
            items = uiFilter(items);
            const groups = {}; 
            const orderList = [];

            items.forEach(i => {
                const gid = i.gid || 'OTHER';
                if (!groups[gid]) {
                    // ★★★ 修复：读取后端传回的 gidx 用于 CSS 排序 ★★★
                    groups[gid] = { name: i.gn, core: null, subs: [], maxSts: 0, gidx: (i.gidx !== undefined ? i.gidx : 999) };
                    orderList.push(gid);
                }

                if (i.primary && i.sts > groups[gid].maxSts) groups[gid].maxSts = i.sts;

                const isBigMode = ['NET', 'DISK', 'DATA'].includes(gid);
                // [Fix] 判定核心指标 (Core/Ring) 的逻辑
                // 之前只通过 'Load' 关键字判断，但首次渲染时可能因为数据不全或其他原因导致误判
                // 这里增强判断逻辑：如果是 CPU/GPU/MEM 组，且是负载/使用率相关的项，则视为核心项
                const isLoad = (i.k.includes('Load') || (i.u.includes('%') && !i.k.includes('Fan'))) && !i.k.includes('Fan');
                
                // 确保只有特定的组才会有圆环 (Standard Layout)
                const isStdLayout = !isBigMode && gid !== 'DASH';

                if (isStdLayout && isLoad && !groups[gid].core) {
                    groups[gid].core = i;
                } else {
                    groups[gid].subs.push(i);
                }
            });

            // ★★★ 核心修复：确保 DASH 组始终在最上方 (现在使用 CSS order，这里不再需要手动调整 orderList) ★★★
            // const dashIdx = orderList.indexOf('DASH');
            // if (dashIdx > -1) { ... }

            orderList.forEach(gid => {
                const grp = groups[gid];
                const isBig = ['NET', 'DISK', 'DATA'].includes(gid);
                const isDash = gid === 'DASH'; // 识别 DASH 组

                if (!cards[gid]) {
                    const div = document.createElement('div');
                    
                    // ★★★ 核心修复：应用 CSS order 属性，彻底解决乱序问题 ★★★
                    div.style.order = isDash ? -999 : grp.gidx;

                    let content = '';
                    if (isDash) {
                        // DASH 布局
                        content = `<div class='layout-dash' id='dash-${gid}'></div>`;
                    } else if (isBig) {
                        content = `<div class='layout-big' id='big-${gid}'></div>`;
                    } else if (webui.cardStyle === 'chart') {
                        // 曲线图样式：左侧历史折线 + 右侧指标行（#626）
                        content = buildChartLayout(gid, grp);
                    } else {
                        // [Fix] 无论当前是否有核心数据，Standard 布局都强制渲染圆环容器
                        // 这样即使数据晚到，DOM 结构也是完整的，后续 update 时能找到元素
                        const ringHtml = `
                            <div class='ring-container'>
                                <div class='ring-wrap' id='rw-${gid}' style='opacity:${grp.core ? 1 : 0}'>
                                    <svg class='ring-svg' viewBox='0 0 36 36'>
                                        <path class='ring-bg' d='M18 2.0845 a 15.9155 15.9155 0 0 1 0 31.831 a 15.9155 15.9155 0 0 1 0 -31.831' />
                                        <path class='ring-val' id='rp-${gid}' stroke-dasharray='0, 100' d='M18 2.0845 a 15.9155 15.9155 0 0 1 0 31.831 a 15.9155 15.9155 0 0 1 0 -31.831' />
                                    </svg>
                                    <div class='ring-data'>
                                        <div class='rd-val' id='rv-${gid}'>--</div>
                                        <div class='rd-unit' id='ru-${gid}'>%</div>
                                    </div>
                                </div>
                                <div class='rd-name' id='rn-${gid}'>${grp.core ? grp.core.n : '--'}</div>
                            </div>`;
                        
                        content = `<div class='layout-std'>${ringHtml}<div class='detail-list' id='list-${gid}'></div></div>`;
                    }

                    div.innerHTML = `<div class='card-head'>${grp.name}</div>${content}`;
                    board.appendChild(div);
                    
                    // ★★★ DASH 全宽显示 ★★★
                    if (isDash) div.className = 'card full-width';

                    cards[gid] = { 
                        el: div, isBig, isDash,
                        cont: isDash ? div.querySelector(`#dash-${gid}`) : (isBig ? div.querySelector(`#big-${gid}`) : div.querySelector(`#list-${gid}`)),
                        rows: {},
                        // [Fix] 始终绑定 DOM 引用，防止后续数据到达时找不到元素
                        // 曲线图样式没有圆环 DOM，这里必须为 null，否则后续更新会访问不存在的元素而报错
                        core: (isDash || isBig || webui.cardStyle === 'chart') ? null : { 
                            wrap: div.querySelector(`#rw-${gid}`),
                            p: div.querySelector(`#rp-${gid}`), 
                            v: div.querySelector(`#rv-${gid}`), 
                            u: div.querySelector(`#ru-${gid}`),
                            n: div.querySelector(`#rn-${gid}`)
                        }
                    };
                }

                // 更新样式
                if (!isDash) cards[gid].el.className = `card cs-${grp.maxSts}`;
                
                // ★★★ 修复：强制排序 (不再需要，CSS order 已接管) ★★★
                // board.appendChild(cards[gid].el);

                const cObj = cards[gid];

                if (isDash) {
                     grp.subs.forEach(item => {
                        let r = cObj.rows[item.k];
                        if (!r) {
                            const el = document.createElement('div');
                            el.className = 'dash-item';
                            el.innerHTML = `
                                <div class='dash-lbl'>${item.n}</div>
                                <div class='dash-val'>--</div>
                            `;
                            cObj.cont.appendChild(el);
                            cObj.rows[item.k] = { 
                                el, 
                                v: el.querySelector('.dash-val')
                            };
                            r = cObj.rows[item.k];
                        }
                        // 更新数值
                        let valStr = item.v;
                        if (item.u && item.u !== '') valStr += ' ' + item.u;
                        if (r.v.innerText !== valStr) r.v.innerText = valStr;
                        
                        // ★★★ 修复：应用颜色状态 (is-0, is-1, is-2) ★★★
                        // 先移除旧的状态类
                        r.v.classList.remove('is-0', 'is-1', 'is-2');
                        // 添加新的状态类 (如果 sts >= 0)
                        if (item.sts >= 0) r.v.classList.add(`is-${item.sts}`);
                        // 自定义色直接内联（.dash-val.is-N 用的是 color: var(--c-N)，不走 --item-color）
                        applyItemColor(r.v, item, true);

                     });
                } else if (isBig) {
                    grp.subs.forEach((item, idx) => {
                        if (idx > 1) return; 
                        let r = cObj.rows[item.k];
                        if (!r) {
                            const el = document.createElement('div');
                            el.innerHTML = `
                                <div class='big-lbl'>${item.n}</div>
                                <div class='big-val'>--</div>
                                <div class='big-unit'>--</div>
                            `;
                            cObj.cont.appendChild(el);
                            cObj.rows[item.k] = { 
                                el, 
                                v: el.querySelector('.big-val'), 
                                u: el.querySelector('.big-unit') 
                            };
                            r = cObj.rows[item.k];
                        }
                        r.el.className = `big-item is-${item.sts}`;
                        applyItemColor(r.el, item, false);
                        if (r.v.innerText !== item.v) r.v.innerText = item.v;
                        if (r.u.innerText !== item.u) r.u.innerText = item.u;
                    });
                } else {
                    // 曲线图样式：核心指标画成左侧历史折线，右侧仍列出其余指标
                    if (grp.core && webui.cardStyle === 'chart') {
                        updateChart(gid, grp.core);
                    }

                    // [Fix] 渲染或更新 Core Ring 数据
                    // 如果之前 core 是隐藏的（因为首次加载时没数据），现在有数据了就显示出来
                    if (grp.core && cObj.core) {
                        cObj.core.wrap.style.opacity = '1'; // 确保显示
                        cObj.core.wrap.className = `ring-wrap is-${grp.core.sts}`;
                        applyItemColor(cObj.core.wrap, grp.core, false);
                        cObj.core.v.innerText = grp.core.v;
                        cObj.core.u.innerText = grp.core.u;
                        cObj.core.n.innerText = grp.core.n;
                        let pct = Math.min(Math.max(grp.core.pct, 0), 100);
                        cObj.core.p.setAttribute('stroke-dasharray', `${pct}, 100`);
                    }

                    grp.subs.forEach(item => {
                        let r = cObj.rows[item.k];
                        if (!r) {
                            const el = document.createElement('div');
                            // 进度条只在服务端标记 bar=true 时创建，判定与桌面端 BarVisibility 一致：
                            // 文本项（电池剩余时间/容量）与流量类（NET/DISK/DATA）没有上限语义，不建条。
                            el.innerHTML = `
                                <div class='d-info'>
                                    <span class='d-lbl'>${item.n}</span>
                                    <div><span class='d-val-box'>--</span><span class='d-unit'></span></div>
                                </div>
                                ${item.bar ? `<div class='d-bar-bg'><div class='d-bar-fill'></div></div>` : ''}
                            `;
                            cObj.cont.appendChild(el);
                            cObj.rows[item.k] = { 
                                el,
                                v: el.querySelector('.d-val-box'), 
                                u: el.querySelector('.d-unit'),
                                b: el.querySelector('.d-bar-fill')
                            };
                            r = cObj.rows[item.k];
                        }
                        r.el.className = `d-row is-${item.sts}`;
                        applyItemColor(r.el, item, false);
                        if (r.v.innerText !== item.v) r.v.innerText = item.v;
                        if (r.u.innerText !== item.u) r.u.innerText = item.u;
                        if (r.b) r.b.style.width = Math.min(Math.max(item.pct, 0), 100) + '%';
                    });
                }
            });

            // 每核心条带：数据随快照下发（cpuCores），开关在服务端控制是否输出
            renderCores(coreData);
        }

        connect();
    </script>
</body>
</html>";
    }
}