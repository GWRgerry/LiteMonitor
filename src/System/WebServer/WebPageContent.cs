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
            --bg: #000000;
            --card: #141417;
            --border: #27272a;
            --text-main: #f4f4f5;
            --text-sub: #a1a1aa;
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
        /* 浅色主题（跟随到浅色桌面主题或浅色预设）下，顶栏状态标签不能再用深色底，否则文字几乎看不见 */
        body.theme-light .tag, body.theme-light .item-row button { background: var(--bg); border-color: var(--border); color: var(--text-main); }
        body.theme-light .inp, body.theme-light .p-row select, body.theme-light .p-row input[type=color], body.theme-light .panel textarea { background: var(--bg); color: var(--text-main); }
        .tag b { color: var(--text-main); margin-right: 6px; opacity: 0.5; font-weight: normal; }

        /* --- Grid --- */
        /* 卡片网格：行列由 <html> 上的 CSS 变量驱动（--grid-cols / --grid-rows / --card-h / --grid-gap），
           由 JS 的 applyGrid() 在每次 applyWebUi() 之后写入。
           变量没写入时（脚本还没跑、或用户用了自定义整页模板）沿用旧的 auto-fit 行为，外观不变。 */
        .dashboard {
            max-width: 1200px; margin: 0 auto;
            display: grid;
            grid-template-columns: repeat(auto-fit, minmax(min(450px, 100%), 1fr));
            gap: 24px;
        }
        /* 行列模式：自动铺满与手动行列都走这条规则，列数只认变量 */
        html[data-grid] .dashboard {
            grid-template-columns: repeat(var(--grid-cols, 1), minmax(0, 1fr));
            gap: var(--grid-gap, 24px);
            align-content: start;
            /* 必须清掉原规则的 margin: 0 auto：body 变成 flex 列容器后，交叉轴上的 auto 外边距
               会取消 stretch，网格会收缩成内容宽（实测只剩 28px），铺不满一屏。 */
            margin: 0;
            width: 100%;
        }
        /* 自动铺满（autoFit）：卡片区高度 = 视口 - 顶栏，行高按行数等分（1fr）。
           只要算出来的行列装得下，就绝不会出现页面滚动条。 */
        html[data-grid='fit'] body {
            height: 100vh; box-sizing: border-box; overflow: hidden;
            padding: 12px 16px; display: flex; flex-direction: column;
        }
        html[data-grid='fit'] .header { margin-bottom: 10px; padding-bottom: 10px; }
        html[data-grid='fit'] .dashboard {
            flex: 1 1 auto; min-height: 0; max-width: none;
            grid-auto-rows: minmax(0, 1fr); overflow: hidden;
        }
        html[data-grid='fit'] .card { padding: var(--card-pad, 16px); gap: 10px; min-height: 0; }
        html[data-grid='fit'] .card-head { font-size: 0.95rem; }
        /* 一个屏幕装下所有卡片时，圆环按行高收缩（--ring-size 由 applyGrid 写入），避免固定 130px 圆环被卡片 height 裁切；
           同时把明细行压紧，4 行指标的卡片在 150px 行高下也放得下。圆环下方的指标名在 fit 模式隐藏（卡头已有组名）。 */
        html[data-grid='fit'] .ring-wrap { width: var(--ring-size, 130px); height: var(--ring-size, 130px); }
        html[data-grid='fit'] .ring-container .rd-name { display: none; }
        html[data-grid='fit'] .ring-wrap .rd-val { font-size: 1.5rem; }
        html[data-grid='fit'] .ring-wrap .rd-unit { font-size: .8rem; }
        html[data-grid='fit'] .detail-list { gap: 4px; overflow: hidden; }
        html[data-grid='fit'] .d-cores { height: 18px; }
        /* 4 列时卡片只有 ~275px 宽：圆环与明细之间 30px 间距太占地方，压到 12px，否则明细行会被挤成 3 行 */
        html[data-grid='fit'] .layout-std { gap: 12px; }
        html[data-grid='fit'] .ring-container { min-width: 0; }
        html[data-grid='fit'] .detail-list .d-info { gap: 6px; }
        html[data-grid='fit'] .detail-list .d-info > div { min-width: 0; white-space: nowrap; }
        html[data-grid='fit'] .detail-list .d-lbl { white-space: nowrap; flex: 0 1 auto; min-width: 0; font-size: .78rem; }
        html[data-grid='fit'] .detail-list .d-info { gap: 4px; }
        html[data-grid='fit'] .d-row { gap: 1px; }
        html[data-grid='fit'] .d-lbl { font-size: .8rem; }
        html[data-grid='fit'] .d-val-box { font-size: 1.05rem; }
        html[data-grid='fit'] .d-unit { font-size: .78rem; }
        html[data-grid='fit'] .layout-big .big-val { font-size: 1.7rem; }
        html[data-grid='fit'] .layout-big .big-lbl { font-size: .8rem; }
        html[data-grid='fit'] .layout-big .big-unit { font-size: .8rem; }
        /* 自动铺满时卡片高度由行高决定，曲线框不能再用 150px 的下限，否则矮卡片会被撑破 */
        html[data-grid='fit'] .chart-box { min-height: 0; max-height: none; }
        html[data-grid='fit'] .layout-chart { min-height: 0; }
        html[data-grid='fit'] .detail-list { min-height: 0; overflow: hidden; }
        /* 手动行列（autoFit 关闭）不改字号，但卡片高度按 --card-h 固定 */
        html[data-grid='manual'] .chart-box { min-height: 0; }
        /* 一屏装不下（卡片太多 / 屏幕太矮）时退回「定高 + 纵向滚动」，
           宁可滚动也不把卡片压成一条；横向仍然不滚。 */
        html[data-grid='fit-scroll'] body { overflow-x: hidden; }
        html[data-grid='fit-scroll'] .dashboard,
        html[data-grid='manual'] .dashboard {
            max-width: none; grid-auto-rows: minmax(var(--card-h, 220px), auto);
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
            position: relative; width: var(--ring-size, 130px); height: var(--ring-size, 130px); flex-shrink: 0; 
        }
        .ring-container {
            display: flex; flex-direction: column; align-items: center;
            flex-shrink: 0;
        }
        /* 圆环路径本身从 12 点方向开始顺时针画，不能再旋转 -90deg（旧代码多转一次把起点挪到 9 点，
           导致填充弧既从错误位置开始、看起来比例也不对）。 */
        .ring-svg { width: 100%; height: 100%; }
        .ring-bg { fill: none; stroke: #27272a; stroke-width: 3.5; }
        
        .ring-val { 
            fill: none; stroke: var(--item-color, var(--c-0)); 
            stroke-width: 3.5; stroke-linecap: round; 
            transition: stroke-dasharray var(--t-ring, 0.6s) ease;
        }
        /* 0%（空环）与 100%（整环）时圆角线帽会在起点留下圆点/凸起，改用平头；其余比例保留圆角 */
        .ring-val.is-zero, .ring-val.is-full { stroke-linecap: butt; }
        .ring-data { 
            position: absolute; inset: 0; padding: 0 6px; box-sizing: border-box;
            display: flex; flex-direction: column; justify-content: center; align-items: center; 
            min-width: 0;
        }
        .rd-name { 
            font-size: 0.9rem; color: var(--text-sub); margin-top: 8px; 
            font-weight: 600; letter-spacing: 1px;
            text-align: center;
        }
        /* 大数值（13.8 GB / 999 %）不换行、不溢出：基线 2.2rem，JS fitRingValue() 再按实际宽度收缩 */
        .rd-val {
            font-size: 2.2rem; font-weight: 800; line-height: 1; margin-top: 10px;
            white-space: nowrap; max-width: 100%; text-align: center;
            letter-spacing: -0.02em; font-variant-numeric: tabular-nums;
        }
        .rd-unit { font-size: 1rem; color: var(--text-sub); margin-top: 2px; white-space: nowrap; max-width: 100%; }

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
        /* 一图多线：极小图例（色块 + 名称），固定 9px、半透明，绝对定位不参与布局。
           横向单行、只占顶部约 12px：竖排 4 行会盖掉小图一半高度（实测 47px / 图高 112px）。
           多线时 JS 会把绘图区顶部下移（plot.style.top），保证曲线不会被图例压住。 */
        .chart-legend {
            position: absolute; left: 5px; right: 5px; top: 3px; z-index: 2;
            display: flex; flex-direction: row; flex-wrap: wrap; align-items: center;
            gap: 1px 6px; overflow: hidden; pointer-events: none;
            font-size: 9px; line-height: 1.35; opacity: .75;
            max-height: 26px;   /* 最多两行，再多就截断，不能把图吃掉 */
            /* 极淡的底色：曲线峰值可能刚好顶到图例下沿，有底色才不会看起来糊在一起 */
            background: linear-gradient(to bottom, var(--card) 60%, transparent);
            padding-bottom: 1px;
        }
        .chart-legend span {
            display: inline-flex; align-items: center; gap: 3px; min-width: 0; flex: 0 1 auto;
            white-space: nowrap; overflow: hidden; text-overflow: ellipsis; color: var(--text-sub);
        }
        .chart-legend i { flex: 0 0 auto; width: 7px; height: 2px; border-radius: 1px; }
        .chart-legend em { font-style: normal; opacity: .6; flex: 0 0 auto; }
        .chart-cap {
            position: absolute; left: 0; right: 0; bottom: 6px; text-align: center;
            font-size: .72rem; color: var(--text-sub); letter-spacing: .5px;
            /* 底部说明行同时承担「指标名 · 最近 N 分钟」窗口标注：单行、超出用省略号，不换行 */
            white-space: nowrap; overflow: hidden; text-overflow: ellipsis; padding: 0 6px;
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
            /* 加了 html:not([data-grid]) 守卫：JS 接管网格（autoFit / 手动行列）后由 --grid-cols 决定列数，
               这里只在没有 JS 网格（自定义整页模板、脚本未执行）时兜底成单列。 */
            html:not([data-grid]) .dashboard { grid-template-columns: 1fr !important; }
            /* 窄屏（手机竖屏）卡片本来就是单列，曲线框固定占 38%，数值字号略降 */
            .layout-chart { gap: 12px; }
            .chart-box { flex: 0 0 38%; min-height: 110px; max-height: 170px; }
            .layout-chart .d-lbl { font-size: .78rem; }
            .layout-chart .d-val-box { font-size: 1.15rem; }
            .layout-chart .d-unit { font-size: .72rem; }
        }
        /* 横屏手机：宽而矮。用 max-height 判定，844x390 这类宽度超过 768 的设备也能命中 */
        @media (orientation: landscape) and (max-height: 520px) {
            html:not([data-grid]) .dashboard { grid-template-columns: repeat(auto-fit, minmax(320px, 1fr)) !important; }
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

                <h4>网格 / Grid</h4>
                <div class='p-row'><label>自动铺满一屏 / Fit to screen</label><input type='checkbox' id='ui-auto-fit'></div>
                <div class='p-row'><label>列数 / Columns</label><select id='ui-grid-cols'><option value='0'>自动 / Auto</option><option value='1'>1</option><option value='2'>2</option><option value='3'>3</option><option value='4'>4</option><option value='5'>5</option><option value='6'>6</option><option value='7'>7</option><option value='8'>8</option></select></div>
                <div class='p-row'><label>行数 / Rows</label><select id='ui-grid-rows'><option value='0'>自动 / Auto</option><option value='1'>1</option><option value='2'>2</option><option value='3'>3</option><option value='4'>4</option><option value='5'>5</option><option value='6'>6</option><option value='7'>7</option><option value='8'>8</option></select></div>
                <div class='p-row'><label>卡片跨列×跨行 / Card span</label>
                    <span style='display:flex;gap:6px;align-items:center;'>
                        <select id='ui-span-card' style='max-width:110px;'></select>
                        <input type='number' id='ui-span-cols' min='1' max='4' step='1' value='1' style='width:52px;'>
                        <input type='number' id='ui-span-rows' min='1' max='4' step='1' value='1' style='width:52px;'>
                        <button class='btn-ghost' type='button' onclick='applySpanInput()' style='padding:2px 8px;'>设置</button>
                    </span>
                </div>
                <div class='item-list' id='ui-span-list' style='max-height:120px;'></div>

                <h4>卡片曲线 / Card curves</h4>
                <div class='p-row'><label>时间窗口 / Time window</label><select id='ui-chart-window'><option value='1'>最近 1 分钟 / 1 min</option><option value='5'>最近 5 分钟 / 5 min</option><option value='15'>最近 15 分钟 / 15 min</option><option value='30'>最近 30 分钟 / 30 min</option></select></div>
                <div class='p-row'><label>采样点上限 / Max points</label><input type='range' id='ui-chart-points' min='8' max='240' step='4'></div>
                <div class='p-row'><label>编辑卡片 / Card</label><select id='ui-chart-card' style='max-width:180px;'></select></div>
                <div class='item-list' id='ui-chart-metrics' style='max-height:180px;'></div>
                <div class='p-row' style='font-size:0.75rem;color:var(--text-sub);display:block;'>曲线只显示「最近 N 分钟」内的时间窗口数据（默认 5 分钟，可调），窗口随时间自然左移；采样点上限只用于限制内存里的点数。各条曲线量纲不同（%、GHz、W、°C），图里按各自历史峰值归一到相对比例，图例标注「相对比例」。不勾选任何曲线时沿用旧行为：只画该卡片的核心负载一条线。</div>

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
        // 注意：深色默认值必须与 WebUiConfig / WebThemePalette 保持一致（纯黑背景、提亮的次要文字）。
        const UI_DEFAULTS = {
            theme: 'dark', accent: '#10b981', bg: '#000000', card: '#141417',
            border: '#27272a', textMain: '#f4f4f5', textSub: '#a1a1aa',
            radius: 16, density: 'normal', columns: 0, fontScale: 100,
            cardStyle: 'classic', followDesktopTheme: false,
            showGroupTitle: true, hiddenItems: [], itemOrder: [], customCss: '', customHtml: '',
            // 卡片网格（与 WebUiConfig 同名同义）：autoFit 默认开，行列 0 = 自动
            autoFit: true, gridCols: 0, gridRows: 0, cardSpans: {},
            // 折线图：每卡曲线键列表（空 = 旧行为，只画核心负载一条线）、时间窗口（分钟）与采样点上限
            chartMetrics: {}, chartWindowMinutes: 5, chartPoints: 60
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
                // 旧版默认色（#09090b / #71717a）同样算「没改过」，老配置未迁移到位时也能跟随主题。
                const LEGACY_DEFAULTS = { '#09090b': '#000000', '#71717a': '#a1a1aa' };
                const pick = (userValue, themeValue, dflt) => {
                    const uv = (userValue || '').toLowerCase();
                    const legacy = LEGACY_DEFAULTS[uv];
                    if (!uv || uv === dflt.toLowerCase() || (legacy && legacy === dflt.toLowerCase())) return themeValue;
                    return userValue;
                };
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
            // 基础字号先落下来；自动铺满时 applyGrid 会再乘上 --fit-scale（缩放只在自动模式生效）
            baseFontPx = 16 * (cfg.fontScale / 100);
            root.style.fontSize = baseFontPx + 'px';

            let colStyle = document.getElementById('ui-column-style');
            if (!colStyle) { colStyle = document.createElement('style'); colStyle.id = 'ui-column-style'; document.head.appendChild(colStyle); }
            // 旧的「列数」设置（cfg.columns）改成手动模式下的兜底列数，由 applyGrid 写进 --grid-cols。
            // 这里不能再注入 grid-template-columns !important：它的优先级高于 html[data-grid] .dashboard，
            // 会把网格变量的列数整个盖掉（自动铺满直接失效）。
            colStyle.textContent = '';

            let cssStyle = document.getElementById('custom-css-style');
            if (!cssStyle) { cssStyle = document.createElement('style'); cssStyle.id = 'custom-css-style'; document.head.appendChild(cssStyle); }
            cssStyle.textContent = cfg.customCss || '';

            // 网格必须在 CSS 变量与字号都落定之后算，否则读到的是上一轮的尺寸
            applyGrid();
        }

        // 深拷「每卡曲线」表：值是数组，浅拷贝会让面板勾选直接改到 webui 上
        function cloneMetrics(src) {
            const out = {};
            if (!src) return out;
            for (const k in src) out[k] = Array.isArray(src[k]) ? src[k].slice() : [];
            return out;
        }

        // ===== 卡片网格（自动铺满 / 手动行列 / 每卡跨行列）=====
        // 行列、行高、字号缩放全部写到 <html> 的 CSS 变量上，CSS 只读变量，不再各写一套 grid-template-columns。
        // 三档目标：桌面 1400x900、手机竖屏 390x844、横屏 844x390 都不出现横向滚动条、不裁切数值。
        const GRID_MIN_COL_W = 340;   // 自动模式下每列的最小可用宽度（再窄数值行会被挤断行）
        const GRID_MIN_ROW_H = 260;   // 自动模式下每行的最小可用高度（chart 卡片左图右行所需）
        const GRID_MIN_COLS = 1, GRID_MAX_COLS = 8;
        const GRID_MIN_ROWS = 1, GRID_MAX_ROWS = 8;
        // 字号缩放区间：卡片被压得太狠时最多缩到 0.8，屏幕宽裕时最多放到 1.15
        const FIT_SCALE_MIN = 0.8, FIT_SCALE_MAX = 1.15;
        // 自动铺满时每个候选单元格允许压到的最低宽/高：fit 模式会同步压缩圆环/字号/明细行（见 CSS 的 data-grid='fit' 规则），
        // 低于 260 宽会断行、低于 180 高圆环+明细放不下（fit 模式已压缩圆环/字号/行距）；再小宁可退回 fit-scroll 纵向滚动。
        const GRID_FIT_COL_FLOOR = 260;
        const GRID_FIT_ROW_FLOOR = 180;

        // 当前实际生效的行列（clampCardSpan 用它兜底，必须与写进 CSS 的值一致）
        let gridState = { cols: 1, rows: 1, autoFit: true, cardCount: -1 };
        // 用户设定的基础字号（16px × fontScale），applyGrid 会在自动模式下再乘 --fit-scale
        let baseFontPx = 16;

        // 顶栏占掉的高度（含外边距），用来算卡片区可用高
        function headerHeight() {
            const h = document.querySelector('.header');
            if (!h) return 0;
            const r = h.getBoundingClientRect();
            const cs = getComputedStyle(h);
            return r.height + (parseFloat(cs.marginBottom) || 0) + (parseFloat(cs.marginTop) || 0);
        }

        // 卡片区可用宽高：不用 body 的 scrollHeight，避免被「上一轮已经铺满」的结果反过来影响
        function gridViewport() {
            const w = Math.max(1, window.innerWidth - 32);   // body 左右 padding 12px+16px 的余量
            const h = Math.max(1, window.innerHeight - headerHeight() - 24);
            return { w: w, h: h };
        }

        function clampInt(v, lo, hi) {
            v = parseInt(v, 10);
            if (!isFinite(v)) v = lo;
            return Math.min(hi, Math.max(lo, v));
        }

        // 当前要显示的卡片数。DASH 是整行卡片（grid-column: 1/-1），不占「单元格」但会吃掉一整行，
        // 所以单独用 hasDash 标记，由 autoGrid 在行数预算里加一。
        function gridCardCount() {
            let n = 0;
            for (const gid in cards) {
                if (cards[gid] && !cards[gid].isDash) n++;
            }
            // 首帧卡片还没建出来时，按分组数预估，避免先铺 1 列再跳成 3 列
            if (!n) {
                const gids = {};
                (lastItems || []).forEach(i => { if (i.gid) gids[i.gid] = true; });
                n = Math.max(0, Object.keys(gids).length - (gids.DASH ? 1 : 0));
            }
            return n;
        }

        // 是否有 DASH 整行卡片（有的话要多留一行）
        function hasDashCard() {
            for (const gid in cards) {
                if (cards[gid] && cards[gid].isDash) return true;
            }
            return (lastItems || []).some(i => (i.gid || '') === 'DASH');
        }

        function gridGapFor(cols) { return cols > 4 ? 10 : (cols > 2 ? 14 : 20); }

        // 按视口与卡片数在「所有能一屏放下的候选行列」里挑字号缩放最舒服的一组：
        // 旧算法先定列数再一路加行（1400x900 会推成 3 列 4 行、卡片 153px），行高被压到圆环和明细行
        // 都放不下（用户反馈的裁切）；同时卡片数因 CPU 传感器间歇缺失在 6/7 之间变化时行列会 3x4 <-> 3x3 抖动。
        // 新算法枚举列数：每列实际宽 = (视口宽 - 列间 gap*(cols-1)) / cols，每行实际高同理；
        // 只接受 cellW >= 260 且 cellH >= 210 的候选（否则内容必被裁），在多候选中取 min(cellW/420, cellH/300) 最大者；
        // 并列时取列数少的（卡片更宽）。都不满足就退回 fit-scroll 纵向滚动（行高恢复 GRID_MIN_ROW_H 舒适值）。
        // fits=false 表示按舒适尺寸装不进一屏，此时不缩放字号、允许纵向滚动。
        function autoGrid(viewport, cardCount) {
            const w = viewport.w, h = viewport.h;
            // 首帧卡片还没建好（cardCount=0）时按视口估一个舒适的卡片数，避免算法选成 1 列 1 行再大跳变。
            const cells = Math.max(1, cardCount > 0 ? cardCount
                : (gridState.cardCount > 0 ? gridState.cardCount
                    : Math.ceil(viewport.w / 420) * Math.ceil(viewport.h / 300)));
            const dashRows = hasDashCard() ? 1 : 0;
            // 迟滞：卡片数因传感器瞬态（如 CPU 温度/负载间歇缺失）在 N/N+1 间跳动时，
            // 只要上一轮的行列仍装得下且尺寸达标就不换布局，避免卡片在 3x3 与 4x3 之间来回跳。
            if (gridState && gridState.autoFit && gridState.cols > 0 && gridState.rows > 0) {
                const pCols = gridState.cols, pRows = gridState.rows;
                const pGap = gridGapFor(pCols);
                const pCellW = (w - pGap * (pCols - 1)) / pCols;
                const pCellH = (h - pGap * (pRows - 1)) / pRows;
                const pCap = pCols * Math.max(0, pRows - dashRows);
                if (pCap >= cells && pCellW >= GRID_FIT_COL_FLOOR && pCellH >= GRID_FIT_ROW_FLOOR) {
                    return { cols: pCols, rows: pRows, gap: pGap, cellW: pCellW, cellH: pCellH, fits: true };
                }
            }
            let best = null;
            for (let cols = GRID_MIN_COLS; cols <= GRID_MAX_COLS; cols++) {
                const gap = gridGapFor(cols);
                const cellW = (w - gap * (cols - 1)) / cols;
                if (cellW < GRID_FIT_COL_FLOOR) continue;
                const rows = clampInt(Math.ceil(cells / cols) + dashRows, GRID_MIN_ROWS, GRID_MAX_ROWS);
                const cellH = (h - gap * (rows - 1)) / rows;
                if (cellH < GRID_FIT_ROW_FLOOR) continue;
                const score = Math.min(cellW / 420, cellH / 300);
                if (!best || score > best.score + 1e-6 || (Math.abs(score - best.score) <= 1e-6 && cols < best.cols)) {
                    best = { cols: cols, rows: rows, gap: gap, cellW: cellW, cellH: cellH, score: score };
                }
            }
            if (best) return { cols: best.cols, rows: best.rows, gap: best.gap, cellW: best.cellW, cellH: best.cellH, fits: true };
            const cols = clampInt(Math.floor(w / GRID_MIN_COL_W), GRID_MIN_COLS, GRID_MAX_COLS);
            const gap = gridGapFor(cols);
            const rows = clampInt(Math.ceil(cells / cols) + dashRows, GRID_MIN_ROWS, GRID_MAX_ROWS);
            return { cols: cols, rows: rows, gap: gap, cellW: w / Math.max(1, cols), cellH: h / Math.max(1, rows), fits: false };
        }

        function applyGrid() {
            const root = document.documentElement;
            const cfg = webui || {};
            const viewport = gridViewport();
            const cardCount = gridCardCount();
            const auto = autoGrid(viewport, cardCount);

            const autoFit = cfg.autoFit !== false;   // 默认开
            let cols, rows;
            if (autoFit) {
                cols = auto.cols;
                rows = auto.rows;
            } else {
                // 手动模式：某一维填 0 就沿用该方向的自动值，字号不再缩放。
                // 列数还兼容旧设置 cfg.columns（老版本只有「列数」一个字段，没有 gridCols）。
                cols = clampInt(cfg.gridCols, 0, GRID_MAX_COLS) || clampInt(cfg.columns, 0, GRID_MAX_COLS) || auto.cols;
                rows = clampInt(cfg.gridRows, 0, GRID_MAX_ROWS) || auto.rows;
            }

            gridState = { cols: cols, rows: rows, autoFit: autoFit, cardCount: cardCount };

            // 装得下：行高由 1fr 均分（CSS grid-auto-rows: minmax(0,1fr)），--card-h 只作兜底；
            // 装不下：退回舒适行高 GRID_MIN_ROW_H，卡片不再被压扁，改由 fit-scroll 纵向滚动。
            const fits = autoFit && auto.fits;
            const gap = gridGapFor(cols);
            const rowH = fits
                ? Math.max(96, Math.floor((viewport.h - gap * (rows - 1)) / Math.max(1, rows)))
                : Math.max(GRID_MIN_ROW_H, Math.floor((viewport.h - gap * (rows - 1)) / Math.max(1, rows)));

            root.style.setProperty('--grid-cols', cols);
            root.style.setProperty('--grid-rows', rows);
            root.style.setProperty('--card-h', rowH + 'px');
            root.style.setProperty('--grid-gap', gap + 'px');
            root.style.setProperty('--card-pad', (cols > 4 ? 10 : (cols > 2 ? 12 : 16)) + 'px');

            root.setAttribute('data-grid', !autoFit ? 'manual' : (fits ? 'fit' : 'fit-scroll'));

            // 字号缩放只作用于自动铺满：按实际单元格尺寸相对「舒适尺寸」估比例，夹到 [0.8, 1.15]。
            // 手动模式不缩放（用户已经自己定了行列，字号只受 fontScale 控制）。
            const padPx = cols > 4 ? 10 : (cols > 2 ? 12 : 16);
            let fitScale = 1;
            if (autoFit) {
                const cellW = (viewport.w - gap * (cols - 1)) / cols;
                const cellH = (viewport.h - gap * (rows - 1)) / rows;
                const scaleW = cellW / 420;
                const scaleH = cellH / 300;
                fitScale = Math.min(FIT_SCALE_MAX, Math.max(FIT_SCALE_MIN, Math.min(scaleW, scaleH)));
                root.style.setProperty('--fit-scale', fitScale.toFixed(3));
                root.style.fontSize = (baseFontPx * fitScale).toFixed(2) + 'px';
            } else {
                root.style.removeProperty('--fit-scale');
                root.style.fontSize = baseFontPx + 'px';
            }

            // 自动铺满时圆环必须跟着行高一起缩：卡片 rowH 只有 150~180px 时固定 130px 的圆环会被卡片裁掉。
            // 估算卡片内高 = 行高 - 上下内边距 - 边框 - 标题行 - 间距，圆环取其中可用高度（夹 56..130）。
            let ringPx = 130;
            if (autoFit) {
                const rowPx = Math.max(60, (viewport.h - gap * (rows - 1)) / Math.max(1, rows));
                const headPx = 0.95 * (baseFontPx * fitScale) * 1.45;
                // 卡片内高 = 行高 - 上下内边距(各 padPx) - 2px 边框 - 标题行 - 标题与内容间距(10px)；
                // 圆环最多占内高的 62%（还要给右侧/下方明细留空间），夹到 52..130。
                const availPx = rowPx - padPx * 2 - 2 - headPx - 10;
                const cellW = (viewport.w - gap * (cols - 1)) / cols;
                // 圆环也不能超过单元格宽度的 30%，否则并排的明细列表被挤窄（「已提交内存」会被挤成 3 行）。
                ringPx = Math.max(52, Math.min(130, Math.floor(Math.min(availPx * 0.82, cellW * 0.30))));
                root.style.setProperty('--ring-size', ringPx + 'px');
            } else {
                root.style.removeProperty('--ring-size');
            }

            clampAllCardSpans();
            refitRings();
        }

        // 解析 形如 2x1 的跨度串（先列后行）→ {c:2, r:1}；非法值按 1x1
        function parseCardSpan(v) {
            const m = /^([1-4])x([1-4])$/.exec(String(v || '').trim().toLowerCase());
            if (!m) return { c: 1, r: 1 };
            return { c: parseInt(m[1], 10), r: parseInt(m[2], 10) };
        }

        // 跨度不能超过当前行列数，否则卡片会撑出网格、把后面的卡片挤到屏幕外
        function clampCardSpan(gid) {
            const raw = (webui && webui.cardSpans) ? webui.cardSpans[gid] : '';
            const span = parseCardSpan(raw);
            const c = Math.min(span.c, Math.max(1, gridState.cols));
            const r = Math.min(span.r, Math.max(1, gridState.rows));
            return { c: c, r: r };
        }

        // 把跨度写到卡片根元素上（grid-column / grid-row 的 span）
        function applyCardSpan(gid) {
            const card = cards[gid];
            if (!card || !card.el) return;
            const span = clampCardSpan(gid);
            card.el.style.gridColumn = span.c > 1 ? 'span ' + span.c : '';
            card.el.style.gridRow = span.r > 1 ? 'span ' + span.r : '';
        }

        function clampAllCardSpans() {
            for (const gid in cards) applyCardSpan(gid);
        }

        // 视口/字号变化后，已存在卡片的圆环数值要重新按新宽度收缩
        function refitRings() {
            for (const gid in cards) {
                const c = cards[gid];
                if (c && c.core) fitRingValue(c.core.v, c.core.wrap);
            }
        }

        // 视口尺寸变化（旋屏、拖动窗口）要重算：只在尺寸真的变了才跑，避免布局抖动
        let gridResizeTimer = null;
        let gridLastSize = '';
        function scheduleApplyGrid() {
            if (gridResizeTimer) return;
            gridResizeTimer = setTimeout(() => {
                gridResizeTimer = null;
                const size = window.innerWidth + 'x' + window.innerHeight;
                if (size === gridLastSize) return;
                gridLastSize = size;
                applyGrid();
            }, 120);
        }
        window.addEventListener('resize', scheduleApplyGrid);
        window.addEventListener('orientationchange', scheduleApplyGrid);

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
            // 卡片数量变了（隐藏项 / 样式切换），行列要重算
            applyGrid();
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
                itemOrder: (webui.itemOrder || []).slice(),
                // 两个字典必须深拷一层，否则面板里的改动会直接写进 webui（取消也回不去）
                cardSpans: Object.assign({}, webui.cardSpans || {}),
                chartMetrics: cloneMetrics(webui.chartMetrics)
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
                        itemOrder: (webui.itemOrder || []).slice(),
                        cardSpans: Object.assign({}, webui.cardSpans || {}),
                        chartMetrics: cloneMetrics(webui.chartMetrics)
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

            // 网格 / 曲线
            document.getElementById('ui-auto-fit').checked = d.autoFit !== false;
            document.getElementById('ui-grid-cols').value = String(d.gridCols || 0);
            document.getElementById('ui-grid-rows').value = String(d.gridRows || 0);
            document.getElementById('ui-chart-window').value = String(chartWindowMinutesOf(d));
            document.getElementById('ui-chart-points').value = String(d.chartPoints || 60);
            buildSpanCardList();
            buildSpanList();
            buildChartCardList();
            buildChartMetricList();

            buildItemList();
        }

        // ===== 面板里的网格 / 曲线控件 =====
        // 可选卡片 = 当前页面上真实存在的分组（DASH 是信息卡，不参与跨度与曲线）
        function availableCards() {
            const seen = {};
            const list = [];
            (lastItems || []).forEach(i => {
                const gid = i.gid || 'OTHER';
                if (gid === 'DASH' || seen[gid]) return;
                seen[gid] = true;
                list.push({ gid: gid, name: i.gn || gid });
            });
            return list;
        }

        function ensureSelectOptions(sel, cards) {
            const prev = sel.value;
            sel.innerHTML = '';
            cards.forEach(c => {
                const o = document.createElement('option');
                o.value = c.gid;
                o.innerText = c.name + ' / ' + c.gid;
                sel.appendChild(o);
            });
            if (prev) sel.value = prev;
            if (!sel.value && sel.options.length) sel.value = sel.options[0].value;
        }

        function buildSpanCardList() {
            ensureSelectOptions(document.getElementById('ui-span-card'), availableCards());
        }

        function buildChartCardList() {
            ensureSelectOptions(document.getElementById('ui-chart-card'), availableCards());
        }

        // 已设置的跨度列表（可逐项删除）
        function buildSpanList() {
            const box = document.getElementById('ui-span-list');
            box.innerHTML = '';
            const spans = uiDraft.cardSpans || {};
            const gids = Object.keys(spans);
            if (!gids.length) {
                const empty = document.createElement('div');
                empty.className = 'item-row';
                empty.innerText = '还没有设置跨度，卡片默认 1×1';
                box.appendChild(empty);
                return;
            }
            gids.forEach(gid => {
                const row = document.createElement('div');
                row.className = 'item-row';
                const nm = document.createElement('span');
                nm.className = 'nm';
                nm.innerText = gid + ' → ' + spans[gid];
                const del = document.createElement('button');
                del.innerText = '删除';
                del.addEventListener('click', () => {
                    delete uiDraft.cardSpans[gid];
                    buildSpanList();
                });
                row.appendChild(nm); row.appendChild(del);
                box.appendChild(row);
            });
        }

        // 「设置」按钮：把下拉选中的卡片写成 列x行
        function applySpanInput() {
            const gid = document.getElementById('ui-span-card').value;
            if (!gid) return;
            const c = clampInt(document.getElementById('ui-span-cols').value, 1, 4);
            const r = clampInt(document.getElementById('ui-span-rows').value, 1, 4);
            if (!uiDraft.cardSpans) uiDraft.cardSpans = {};
            uiDraft.cardSpans[gid] = c + 'x' + r;
            buildSpanList();
        }

        // 曲线勾选列表：列出该卡片可选的指标（该组所有监控项）
        function buildChartMetricList() {
            const box = document.getElementById('ui-chart-metrics');
            box.innerHTML = '';
            const gid = document.getElementById('ui-chart-card').value;
            if (!gid) {
                const empty = document.createElement('div');
                empty.className = 'item-row';
                empty.innerText = '连接成功后可用';
                box.appendChild(empty);
                return;
            }
            const chosen = (uiDraft.chartMetrics && uiDraft.chartMetrics[gid]) ? uiDraft.chartMetrics[gid] : [];
            const items = (lastItems || []).filter(i => (i.gid || 'OTHER') === gid);
            if (!items.length) {
                const empty = document.createElement('div');
                empty.className = 'item-row';
                empty.innerText = '该卡片暂无可选指标';
                box.appendChild(empty);
                return;
            }
            items.forEach(item => {
                const row = document.createElement('div');
                row.className = 'item-row';
                const cb = document.createElement('input');
                cb.type = 'checkbox';
                cb.checked = chosen.indexOf(item.k) >= 0;
                // 每卡最多 6 条（与后端 WebUiConfig.MaxChartSeriesPerCard 一致）
                cb.addEventListener('change', () => toggleChartMetric(gid, item.k, cb.checked, cb));
                const nm = document.createElement('span');
                nm.className = 'nm';
                nm.innerText = item.n + ' [' + item.k + ']';
                row.appendChild(cb); row.appendChild(nm);
                box.appendChild(row);
            });
        }

        function toggleChartMetric(gid, key, checked, cb) {
            if (!uiDraft.chartMetrics) uiDraft.chartMetrics = {};
            let list = uiDraft.chartMetrics[gid];
            if (!Array.isArray(list)) list = uiDraft.chartMetrics[gid] = [];
            const idx = list.indexOf(key);
            if (checked && idx < 0) {
                if (list.length >= 6) { if (cb) cb.checked = false; toast('每张卡片最多 6 条曲线', true); return; }
                list.push(key);
            }
            if (!checked && idx >= 0) list.splice(idx, 1);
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
                customHtml: document.getElementById('ui-custom-html').value,
                // 网格：自动铺满 + 手动行列（0 = 自动）
                autoFit: document.getElementById('ui-auto-fit').checked,
                gridCols: parseInt(document.getElementById('ui-grid-cols').value, 10) || 0,
                gridRows: parseInt(document.getElementById('ui-grid-rows').value, 10) || 0,
                cardSpans: Object.assign({}, uiDraft.cardSpans || {}),
                // 曲线：每卡指标列表 + 时间窗口（分钟）+ 采样点上限
                chartMetrics: Object.assign({}, uiDraft.chartMetrics || {}),
                chartWindowMinutes: Math.min(120, Math.max(1, parseInt(document.getElementById('ui-chart-window').value, 10) || 5)),
                chartPoints: parseInt(document.getElementById('ui-chart-points').value, 10) || 60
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
            uiDraft = Object.assign({}, UI_DEFAULTS, { hiddenItems: [], itemOrder: [], cardSpans: {}, chartMetrics: {} });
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

        document.getElementById('ui-chart-card').addEventListener('change', buildChartMetricList);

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

        // 圆环中心大数值自适应字号：默认 2.2rem（手机 1.5rem），文字太宽时按比例缩小，
        // 保证 100%~999% 与 GB/MB 等长数值在 130px 圆环内不换行、不溢出。
        // 只在「文字 / 容器宽度 / 根字号」变化时重算，避免每帧都清内联字号触发布局抖动。
        let ringMeasureCtx = null;

        function fitRingValue(vEl, wrapEl) {
            if (!vEl || !wrapEl || !vEl.innerText) return;
            const rootPx = getComputedStyle(document.documentElement).fontSize || '';
            const key = vEl.innerText + '|' + wrapEl.clientWidth + '|' + rootPx;
            if (vEl._fitKey === key) return;
            vEl._fitKey = key;
            // 先清掉上一次的内联字号，量出 CSS 定义的基准字号
            vEl.style.fontSize = '';
            const cs = getComputedStyle(vEl);
            const basePx = parseFloat(cs.fontSize) || 30;
            if (!ringMeasureCtx) ringMeasureCtx = document.createElement('canvas').getContext('2d');
            if (!ringMeasureCtx) return;
            ringMeasureCtx.font = cs.fontWeight + ' ' + basePx + 'px ' + cs.fontFamily;
            const textW = ringMeasureCtx.measureText(vEl.innerText).width;
            // 圆环内径约 88%，左右各留一点边距
            const avail = Math.max(20, wrapEl.clientWidth - Math.max(18, wrapEl.clientWidth * 0.2));
            if (textW > avail) {
                const fitted = Math.max(10, basePx * avail / textW);
                vEl.style.fontSize = fitted.toFixed(2) + 'px';
            }
        }

        // ===== 历史曲线（#626 卡片样式）=====
        // 只在 chart 样式下用：随每次推送往每个核心指标追加一个「带时间戳」的点。
        // 曲线按时间窗口裁剪：只显示 [now - chartWindowMinutes, now] 内的点，窗口边界滚动时曲线自然左移；
        // 时间窗口是绝对时间（分钟），刷新率变化时语义不变。
        // chartPoints 只作采样点上限保护（8..240，默认 60），防止长时间高刷新率下内存无限增长。
        const CHART_MIN_WINDOW_MIN = 1, CHART_MAX_WINDOW_MIN = 120;

        function chartPointCount() {
            const n = parseInt((webui && webui.chartPoints), 10);
            return (isFinite(n) && n >= 8 && n <= 240) ? n : 60;
        }

        // 时间窗口（分钟）：1..120，默认 5；显式传入 cfg 供面板草稿使用
        function chartWindowMinutesOf(cfg) {
            const n = parseInt((cfg && cfg.chartWindowMinutes), 10);
            return (isFinite(n) && n >= CHART_MIN_WINDOW_MIN && n <= CHART_MAX_WINDOW_MIN) ? n : 5;
        }
        function chartWindowMinutes() { return chartWindowMinutesOf(webui); }
        function chartWindowMs() { return chartWindowMinutes() * 60000; }
        function chartWindowLabel() { return '最近 ' + chartWindowMinutes() + ' 分钟'; }

        // 历史按「指标键 k」分桶：一图多线时每条线各一份历史，互不干扰。
        // 每个点带绝对时间戳 t（毫秒）：{ t, v }，窗口语义因此与刷新率无关。
        const chartHistory = {};   // metricKey -> [{ t, v }]

        function pushChartPoint(key, value, now) {
            if (!key || typeof value !== 'number' || !isFinite(value)) return;
            let arr = chartHistory[key];
            if (!arr) { arr = chartHistory[key] = []; }
            const t = (typeof now === 'number' && isFinite(now)) ? now : Date.now();
            arr.push({ t: t, v: value });
            // 采样点上限保护：超过 chartPoints 就丢掉最老的
            const max = chartPointCount();
            if (arr.length > max) arr.splice(0, arr.length - max);
            // 时间窗口裁剪：丢掉窗口起点之前的点（绝对时间戳，不受刷新率影响）
            const cutoff = t - chartWindowMs();
            let drop = 0;
            while (drop < arr.length && arr[drop].t < cutoff) drop++;
            if (drop > 0) arr.splice(0, drop);
        }

        // 取某条曲线在当前时间窗口 [now - window, now] 内的点（副本，不破坏历史）
        function chartPointsInWindow(key, now) {
            const arr = chartHistory[key] || [];
            const cutoff = now - chartWindowMs();
            const out = [];
            for (let i = 0; i < arr.length; i++) {
                const p = arr[i];
                if (p && p.t >= cutoff && p.t <= now) out.push(p);
            }
            return out;
        }

        // 时间戳 → 绘图区横坐标：窗口左边界是 x=0，右边界（now）是 x=CHART_W，窗口滚动时曲线自然左移
        function chartX(t, now) {
            const win = chartWindowMs();
            if (!win || !isFinite(t)) return 0;
            const r = (t - (now - win)) / win;
            return Math.min(1, Math.max(0, r)) * CHART_W;
        }

        // 多线配色：按序号循环取，颜色全部来自 CSS 变量，跟随主题/强调色自动变化
        const CHART_SERIES_COLORS = ['var(--c-0)', 'var(--c-1)', 'var(--c-2)', 'var(--accent, var(--c-0))'];
        // 卡片配置的曲线键列表（未配置 / 配置为空 = 旧行为，只画核心负载一条线）
        function chartMetricsOf(gid) {
            const m = (webui && webui.chartMetrics) ? webui.chartMetrics[gid] : null;
            return Array.isArray(m) ? m : [];
        }

        // 某条曲线取什么颜色：优先用该指标自己的三色（cn/cw/cc 里当前状态那个），
        // 多线并存时再用序号色区分 —— 否则两条线都取到 --c-0 会完全重合看不出区别。
        function seriesColor(item, index, total) {
            if (total > 1) return CHART_SERIES_COLORS[index % CHART_SERIES_COLORS.length];
            return pickItemColor(item) || CHART_SERIES_COLORS[0];
        }

        // 把数值序列画成折线 + 渐变填充；宽高用 viewBox 归一化，跟随容器尺寸。
        const CHART_W = 100, CHART_H = 40;

        // 单序列（旧行为，保留给「没配置 chartMetrics」的卡片）：
        // 数值按 0..100 的固定刻度画，与 #626 一致；横坐标按时间窗口定位（窗口左边界 0，右边 now = CHART_W）。
        // points 为 [{t, v}]（带时间戳）；为兼容旧调用也接受纯数字数组（此时退回按序号均分）。
        function buildChartSvg(points, sts, now) {
            const arr = (points && points.length) ? points : [];
            now = (typeof now === 'number' && isFinite(now)) ? now : Date.now();
            // 注意：整页在 C# 逐字字符串里，这里只能用单引号，双引号会把外层字符串截断
            if (arr.length < 2) {
                // 点数不够时画一条平线占位，避免卡片高度跳动
                return '<svg class=\'chart-svg\' viewBox=\'0 0 ' + CHART_W + ' ' + CHART_H + '\' preserveAspectRatio=\'none\'>' +
                    '<line x1=\'0\' y1=\'' + (CHART_H - 2) + '\' x2=\'' + CHART_W + '\' y2=\'' + (CHART_H - 2) +
                    '\' stroke=\'currentColor\' stroke-opacity=\'.25\' stroke-width=\'1\' vector-effect=\'non-scaling-stroke\'/></svg>';
            }
            const timed = typeof arr[0] === 'object' && arr[0] !== null;
            const stepX = CHART_W / (arr.length - 1);
            let pts = '';
            let firstX = CHART_W, lastX = 0;
            for (let i = 0; i < arr.length; i++) {
                const raw = timed ? arr[i].v : arr[i];
                const v = Math.min(Math.max(raw, 0), 100);
                const y = CHART_H - (v / 100) * (CHART_H - 2) - 1;
                const x = timed ? chartX(arr[i].t, now) : i * stepX;
                firstX = Math.min(firstX, x); lastX = Math.max(lastX, x);
                pts += (i ? ' ' : '') + x.toFixed(2) + ',' + y.toFixed(2);
            }
            const fill = firstX.toFixed(2) + ',' + CHART_H + ' ' + pts + ' ' + lastX.toFixed(2) + ',' + CHART_H;
            const cls = sts === 2 ? 'chart-line is-2' : (sts === 1 ? 'chart-line is-1' : 'chart-line');
            return '<svg class=\'chart-svg\' viewBox=\'0 0 ' + CHART_W + ' ' + CHART_H + '\' preserveAspectRatio=\'none\'>' +
                '<polygon class=\'chart-fill\' points=\'' + fill + '\'/>' +
                '<polyline class=\'' + cls + '\' points=\'' + pts + '\' vector-effect=\'non-scaling-stroke\'/></svg>';
        }

        // ===== 一图多线 =====
        // seriesList: [{ key, label, color, values }]，同一个坐标系里画多条 polyline。
        //
        // 【为什么每条线各自归一】同一张卡片上的曲线量纲完全不同：
        // 负载是 0..100%，频率是几 GHz，功耗是几十上百 W，温度是几十 °C。
        // 它们共用一个 y 轴的话，功耗线（~100）会把温度线（~60）和频率线（~4）压成一条贴底的直线。
        // 所以每条线各自除以「该系列自己的历史最大值」归一到 [0,1] 再画，
        // 图例里标注「相对比例」提示用户这不是绝对值；右侧指标行仍然给出每个指标的真实数值与单位。
        // 最大值最小取 1，避免全 0 的系列除零后画出 NaN 坐标。
        // seriesList: [{ key, label, color, values }]，values 现在是 [{t, v}]（带时间戳，已按窗口裁剪）。
        // 所有系列共用同一个绝对时间横轴：x = chartX(t, now)，窗口滚动时整条曲线自然左移；
        // 不同时刻开始记录的系列（如刚启用的指标）只在自己的点存在的区间内有线，不会把旧点强行摊满全宽。
        function buildChartSvgMulti(seriesList, opts, now) {
            opts = opts || {};
            now = (typeof now === 'number' && isFinite(now)) ? now : ((opts && typeof opts.now === 'number') ? opts.now : Date.now());
            const list = (seriesList || []).filter(s => s && s.values && s.values.length >= 2);
            if (!list.length) {
                // 点数不够时画一条平线占位，避免卡片高度跳动
                return '<svg class=\'chart-svg\' viewBox=\'0 0 ' + CHART_W + ' ' + CHART_H + '\' preserveAspectRatio=\'none\'>' +
                    '<line x1=\'0\' y1=\'' + (CHART_H - 2) + '\' x2=\'' + CHART_W + '\' y2=\'' + (CHART_H - 2) +
                    '\' stroke=\'currentColor\' stroke-opacity=\'.25\' stroke-width=\'1\' vector-effect=\'non-scaling-stroke\'/></svg>';
            }

            let svg = '<svg class=\'chart-svg\' viewBox=\'0 0 ' + CHART_W + ' ' + CHART_H + '\' preserveAspectRatio=\'none\'>';
            for (let si = 0; si < list.length; si++) {
                const s = list[si];
                const arr = s.values;
                let peak = 1;
                for (let i = 0; i < arr.length; i++) {
                    const pv = (typeof arr[i] === 'object' && arr[i] !== null) ? arr[i].v : arr[i];
                    if (isFinite(pv) && pv > peak) peak = pv;
                }
                let pts = '';
                let firstX = CHART_W, lastX = 0;
                for (let i = 0; i < arr.length; i++) {
                    const timed = typeof arr[i] === 'object' && arr[i] !== null;
                    const raw = timed ? arr[i].v : arr[i];
                    const unsafe = isFinite(raw) ? raw : 0;
                    const v = Math.min(Math.max(unsafe / peak, 0), 1);
                    const y = CHART_H - v * (CHART_H - 2) - 1;
                    const x = timed ? chartX(arr[i].t, now) : (i * (CHART_W / (arr.length - 1)));
                    firstX = Math.min(firstX, x); lastX = Math.max(lastX, x);
                    pts += (i ? ' ' : '') + x.toFixed(2) + ',' + y.toFixed(2);
                }
                // 只有第一条保留面积填充，其余只描线 —— 多条填充会互相盖住，颜色也糊成一片
                if (si === 0) {
                    const fill = firstX.toFixed(2) + ',' + CHART_H + ' ' + pts + ' ' + lastX.toFixed(2) + ',' + CHART_H;
                    svg += '<polygon class=\'chart-fill\' points=\'' + fill + '\' style=\'fill:' + s.color + '\'/>';
                }
                svg += '<polyline class=\'chart-line\' points=\'' + pts + '\' style=\'stroke:' + s.color + '\'' +
                    ' vector-effect=\'non-scaling-stroke\'/>';
            }
            svg += '</svg>';
            return svg;
        }

        // 多线图例：挂在 chart-box 上（不放进 plot 里），这样它和绘图区是兄弟节点，
        // 绘图区可以整体下移，图例绝不会压到曲线。
        // 最多显示 4 条，多的折成 +N；末尾固定一条「相对比例」提示各线量纲不同。
        // 返回图例实际占用的高度（px），updateChart 用它把绘图区往下推。
        // 卡片里的图很窄（桌面 1400x900 时约 146px），4 条一行放不下，所以允许换行，
        // 按实测高度让位——写死一个偏移量的话窄图会压住曲线峰顶。
        function updateChartLegend(boxEl, list, winLabel) {
            if (!boxEl) return 0;
            let el = boxEl.querySelector('.chart-legend');
            const items = (list || []).filter(s => s && s.label);
            if (items.length < 2) {
                // 单线 / 无线：不显示图例，绘图区恢复原始留白
                if (el) el.remove();
                return 0;
            }
            if (!el) { el = document.createElement('div'); el.className = 'chart-legend'; boxEl.appendChild(el); }
            let html = '';
            for (let i = 0; i < items.length && i < 4; i++) {
                html += '<span><i style=\'background:' + items[i].color + '\'></i>' + items[i].label + '</span>';
            }
            if (items.length > 4) html += '<span><em>+' + (items.length - 4) + '</em></span>';
            html += '<span><em>相对比例</em></span>';
            if (winLabel) html += '<span><em>' + winLabel + '</em></span>';
            if (el.innerHTML !== html) {
                el.innerHTML = html;
                // 内容变了才量一次高度（offsetHeight 会触发重排，不能每帧都读）
                el._h = el.offsetHeight || 0;
            }
            return (el._h || 0) + 6;
        }

        // 曲线图卡片骨架：左侧图表 + 右侧指标列
        function buildChartLayout(gid, grp) {
            return '<div class=\'layout-chart\'>' +
                '<div class=\'chart-box\' id=\'cb-' + gid + '\'>' +
                    '<div class=\'chart-grid\'></div>' +
                    '<div class=\'chart-plot\' id=\'cp-' + gid + '\' style=\'position:absolute;inset:8px 8px 22px;\'>' +
                        buildChartSvg([], 0) +
                    '</div>' +
                    '<div class=\'chart-cap\' id=\'cc-' + gid + '\' title=\'' + chartWindowLabel() + '\'>' + (grp.core ? grp.core.n : '') + ' · ' + chartWindowLabel() + '</div>' +
                '</div>' +
                '<div class=\'detail-list\' id=\'list-' + gid + '\'></div>' +
            '</div>';
        }

        // 更新某张卡片的曲线。
        // items 是本组（含核心指标）的全部监控项，用来按 k 取 chartMetrics 里配置的曲线值。
        // 没配置 chartMetrics 的卡片走旧路径：只把核心指标的负载（pct）追加成一条线。
        function updateChart(gid, core, items) {
            const plot = document.getElementById('cp-' + gid);
            if (!plot) return;

            const now = Date.now();
            const metrics = chartMetricsOf(gid);
            const winLabel = chartWindowLabel();
            let svg;
            let capText;
            let lastSeries = [];   // 本次实际画出的曲线列表，供 updateChartLegend 渲染图例

            if (metrics.length) {
                // 多线：配置里每个键都在快照 items 里找对应项，各推一个点
                const byKey = {};
                (items || []).forEach(it => { if (it && it.k) byKey[it.k] = it; });

                const series = [];
                for (let i = 0; i < metrics.length; i++) {
                    const key = metrics[i];
                    const item = byKey[key];
                    // 该项当前没有数据（例如台式机没电池）就跳过，不留空线
                    if (!item) continue;
                    const val = Number(item.pct);
                    // pct = -1 表示该项没有「已用/总量」比例语义（NET/DISK 流量、文本项），
                    // 但它的真实数值仍可画曲线，所以退回解析 v（去掉单位的数字部分）
                    let num = (isFinite(val) && val >= 0) ? val : parseFloat(String(item.v).replace(/[^0-9.\-]/g, ''));
                    if (!isFinite(num)) continue;
                    pushChartPoint(key, num, now);
                    series.push({
                        key: key,
                        label: item.n || key,
                        color: seriesColor(item, series.length, metrics.length),
                        values: chartPointsInWindow(key, now)
                    });
                }
                lastSeries = series;
                svg = buildChartSvgMulti(series, {}, now);
                capText = series.length ? series.map(s => s.label).join(' / ') : (core ? core.n : '');
                // 图里已经有图例时，底部说明行只留一个极简提示，避免与图例重复（窗口标注仍保留）
                if (series.length >= 2) capText = '相对比例 / relative';
            } else {
                // 旧行为（向后兼容）：只画核心负载一条线，0..100 固定刻度
                if (!core) { svg = buildChartSvg([], 0, now); }
                else {
                    pushChartPoint(core.k, core.pct, now);
                    svg = buildChartSvg(chartPointsInWindow(core.k, now), core.sts, now);
                }
                capText = core ? core.n : '';
            }
            // 所有曲线卡片都标注时间窗口，用户一眼看出曲线代表「最近 N 分钟」
            capText = capText ? (capText + ' · ' + winLabel) : winLabel;

            // 多线时把绘图区整体下移「图例实测高度 + 4px」，图例挂在 chart-box 顶部，两者不重叠
            const legendH = updateChartLegend(document.getElementById('cb-' + gid), lastSeries, winLabel);
            const plotTop = legendH > 0 ? legendH + 'px' : '';
            if (plot.style.top !== plotTop) plot.style.top = plotTop;
            if (plot._last !== svg) { plot.innerHTML = svg; plot._last = svg; }
            const cap = document.getElementById('cc-' + gid);
            if (cap) {
                if (cap.innerText !== capText) cap.innerText = capText;
                if (cap.title !== winLabel) cap.title = winLabel;
            }
        }

        function render(items, coreData) {
            lastItems = items;
            items = uiFilter(items);
            // 多设备分组 gid 为 NET2 / DISK2 …，和首选组一样走大数字卡布局
            const isBigGid = g => /^(NET|DISK|DATA)\d*$/.test(g || '');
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

                const isBigMode = isBigGid(gid);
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
                const isBig = isBigGid(gid);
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
                                        <path class='ring-bg' pathLength='100' d='M18 2.0845 a 15.9155 15.9155 0 0 1 0 31.831 a 15.9155 15.9155 0 0 1 0 -31.831' />
                                        <path class='ring-val' id='rp-${gid}' pathLength='100' stroke-dasharray='0 100' d='M18 2.0845 a 15.9155 15.9155 0 0 1 0 31.831 a 15.9155 15.9155 0 0 1 0 -31.831' />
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

                    // 每卡跨行列：卡片建出来后立刻套用（DASH 是整行卡片，不参与跨度）
                    if (!isDash) applyCardSpan(gid);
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
                    // 曲线图样式：核心指标画成左侧历史折线，右侧仍列出其余指标。
                    // 配置了 chartMetrics 的卡片由 updateChart 自己按指标键取多条线，
                    // 这时即使没有核心指标（例如只有功率/温度的卡片）也要画。
                    if (webui.cardStyle === 'chart' && (grp.core || chartMetricsOf(gid).length)) {
                        updateChart(gid, grp.core, grp.core ? [grp.core].concat(grp.subs) : grp.subs);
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
                        // 圆环填充比例必须由真实百分比驱动：0% 空环、100% 整环，线性对应。
                        // 数值非法 / 无比例（pct = -1）按 0% 处理，避免把负数或 NaN 交给 SVG。
                        // 路径带 pathLength='100'，dasharray 的两个值就是「占整环的百分比」。
                        const rawPct = Number(grp.core.pct);
                        const pct = (isFinite(rawPct) && rawPct > 0) ? Math.min(rawPct, 100) : 0;
                        cObj.core.p.setAttribute('stroke-dasharray', `${pct.toFixed(2)} 100`);
                        cObj.core.p.classList.toggle('is-zero', pct <= 0);
                        cObj.core.p.classList.toggle('is-full', pct >= 100);
                        fitRingValue(cObj.core.v, cObj.core.wrap);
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

            // 首帧卡片刚建出来时卡片数是 0，applyGrid 只能用预估；这里用真实数量再校一次。
            // 只有行列真的变了才重写（applyGrid 内部按当前值重算，重复调用代价很小但没必要每帧跑）。
            const count = gridCardCount();
            if (count !== gridState.cardCount) {
                applyGrid();   // 内部会把 cardCount 一起更新
            }
        }

        connect();
    </script>
</body>
</html>";
    }
}
