namespace EQLogParser;

internal static class RaidReportStyle
{
  // EQMenuIconBrush supplies the blue accents; combat time uses the app's green search-highlight family.
  // Dark is screen-only so print always inherits the readable light palette, including the chart series.
  internal const string Css = """
    :root {
      color-scheme: light;
      --page: #eef2f6; --surface: #fff; --header: #f0f4f8; --alt-row: #f7f9fc;
      --ink: #202b35; --muted: #526273; --line: #d7e0e8; --control-line: #8394a4;
      --accent: #3d7baf; --link: #245b89; --selected: #e2eef9; --share: #d5e7f7;
      --combat-bg: #e6efe8; --combat-ink: #2e6041;
      --chart-1: #236ba6; --chart-2: #a65300; --chart-3: #257249; --chart-4: #ad3960; --chart-5: #7045a4;
      --chart-6: #08756e; --chart-7: #896500; --chart-8: #aa4835; --chart-9: #496c93; --chart-10: #5c761e;
      --chart-raid: #455366;
    }

    @media screen {
      :root[data-theme="dark"] {
        color-scheme: dark;
        --page: #191919; --surface: #242424; --header: #303030; --alt-row: #292929;
        --ink: #e1e1e1; --muted: #b4bec8; --line: #41464b; --control-line: #727a83;
        --accent: #4f9fe2; --link: #96c9f4; --selected: #243c50; --share: #284459;
        --combat-bg: #314435; --combat-ink: #b5dfbd;
        --chart-1: #65b4f6; --chart-2: #ffb454; --chart-3: #7fd88f; --chart-4: #f47b9c; --chart-5: #b995fa;
        --chart-6: #5fdcd2; --chart-7: #ffd166; --chart-8: #ff8a5c; --chart-9: #9ecbff; --chart-10: #c2e59c;
        --chart-raid: #c3cbd5;
      }
      table.board > tbody > tr.row > td.name { white-space: nowrap; }
    }

    html { background: var(--page); color: var(--ink); }
    body { margin: 0 auto; max-width: 1260px; padding: 0 clamp(.5rem, 2vw, 1.5rem) 2.5rem; font: 14px/1.45 system-ui, sans-serif; }
    a, a:visited { color: var(--link); text-underline-offset: .17em; }
    :focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
    h1 { margin: .65rem 0; font-size: clamp(1.45rem, 3vw, 2.15rem); line-height: 1.18; overflow-wrap: anywhere; }
    h2 { margin: 0 0 .45rem; font-size: 1.32rem; }
    h4 { margin: .75rem 0 .35rem; font-size: .95rem; }
    .muted, figcaption, .note, .empty, .count { color: var(--muted); }
    .note { max-width: 100ch; margin: .3rem 0 .65rem; }
    .total { color: var(--ink); font-weight: 650; margin: .35rem 0; }
    .help-block { color: var(--muted); }
    .help-block > summary { color: var(--link); display: inline-block; }
    .help-block p { margin: .4rem 0; }
    header.report, nav.rail, main > .pane { background: var(--surface); border: 1px solid var(--line); border-radius: .65rem; }
    header.report { margin-top: 1rem; border-top: 3px solid var(--accent); padding: .9rem clamp(.75rem, 2vw, 1.4rem); }
    header.report > .muted { margin: .65rem 0 0; }
    .report-top { display: flex; flex-wrap: wrap; align-items: center; justify-content: space-between; gap: .4rem 1rem; }
    .brand { margin: 0; color: var(--link); font-weight: 750; }
    .brand span { color: var(--muted); padding-inline-start: .5rem; margin-inline-start: .35rem;
      border-inline-start: 1px solid var(--line); font-size: .78em; letter-spacing: .07em; text-transform: uppercase; }
    .theme-picker:not([hidden]) { display: inline-flex; gap: .12rem; padding: .15rem;
      border: 1px solid var(--line); border-radius: .45rem; background: var(--header); }
    .theme-picker button { border: 1px solid transparent; border-radius: .28rem; padding: .24rem .65rem;
      background: transparent; color: var(--muted); font: inherit; font-weight: 600; cursor: pointer; }
    .theme-picker button:hover { color: var(--link); }
    .theme-picker button[aria-pressed="true"] { background: var(--surface); border-color: var(--control-line); color: var(--link); }
    .report-meta { display: flex; flex-wrap: wrap; gap: .35rem; list-style: none; margin: 0; padding: 0; }
    .report-meta li { padding: .17rem .5rem; border-radius: .35rem; background: var(--header);
      color: var(--muted); font-variant-numeric: tabular-nums; }
    .report-meta li.combat-time { background: var(--combat-bg); color: var(--combat-ink); }

    nav.rail { position: sticky; top: 0; z-index: 3; margin-top: .75rem; overflow-x: auto; }
    nav.rail ul { display: flex; list-style: none; gap: .2rem; padding: .35rem; margin: 0; }
    nav.rail a { display: block; padding: .42rem .64rem; border-radius: .35rem; border-bottom: 2px solid transparent;
      text-decoration: none; white-space: nowrap; color: var(--ink); font-weight: 600; }
    nav.rail a:hover, nav.rail a[aria-current="true"] { color: var(--link); background: var(--selected); }
    nav.rail a[aria-current="true"] { border-bottom-color: var(--accent); }
    nav.rail .count { font-size: .79em; font-weight: 500; margin-inline-start: .1rem; }
    main > .pane { margin-top: .75rem; padding: .85rem clamp(.6rem, 1.8vw, 1.3rem) 1rem; }
    .pane, details.band, details.charts { scroll-margin-top: 4rem; }

    .tools:not([hidden]), .matrix-search:not([hidden]) {
      display: flex; flex-wrap: wrap; align-items: center; gap: .45rem .8rem; margin: .6rem 0;
    }
    .tools label, .matrix-search label { color: var(--muted); }
    input, select { font: inherit; max-width: 100%; padding: .24rem .46rem; color: var(--ink); background: var(--surface);
      border: 1px solid var(--control-line); border-radius: .32rem; }

    .scroll { overflow: auto; max-height: 70vh; border: 1px solid var(--line); border-radius: .4rem; }
    table { border-collapse: separate; border-spacing: 0; width: 100%; font-variant-numeric: tabular-nums; }
    th, td { border-bottom: 1px solid var(--line); padding: .33rem .55rem; text-align: left; vertical-align: top; }
    thead th { position: sticky; top: 0; background: var(--header); white-space: nowrap; z-index: 2; }
    tbody > tr:last-child > :is(th, td) { border-bottom: 0; }
    tbody > tr.row:where(:nth-child(even of tr.row)) { background: var(--alt-row); }
    tbody > tr.row.expanded { background: var(--selected); }
    body.js thead th.sort { cursor: pointer; }
    body.js thead th.sort:hover { background: var(--selected); }
    body.js thead th.sort:not([aria-sort])::after, body.js thead th.sort[aria-sort="none"]::after {
      content: " \2195"; color: var(--muted); font-size: .8em;
    }
    /*
     * A dotted header word means the browser holds its definition in a tooltip. Marking the cell (not a nested element) keeps the
     * header's text plain, and the sort arrow is reset so it does not wear the underline too.
     */
    thead th.has-help { text-decoration: underline dotted var(--muted); text-decoration-skip-ink: none; text-underline-offset: .22em; }
    thead th.has-help::after { text-decoration: none; }
    thead th.sort:focus-visible { outline-offset: -2px; }
    thead th[aria-sort="ascending"]::after { content: " \25B2"; font-size: .7em; color: var(--link); }
    thead th[aria-sort="descending"]::after { content: " \25BC"; font-size: .7em; color: var(--link); }
    td.num, th.num { text-align: right; }
    td.rank { color: var(--muted); text-align: right; }
    td.pct { position: relative; isolation: isolate; }
    td.pct .bar { position: absolute; inset: 3px auto 3px 2px; max-width: calc(100% - 4px);
      border-radius: .22rem; background: var(--share); z-index: -1; }
    body:not(.js) button.expander { display: none; }
    button.expander, .group-action { border: 1px solid var(--line); border-radius: .3rem; background: var(--surface);
      color: var(--link); cursor: pointer; padding: .14rem .38rem; font: inherit; text-decoration: none; }
    button.expander:hover, .group-action:hover { background: var(--selected); }
    .expander-icon::before { content: "\25B8"; }
    tr.row.expanded .expander-icon::before { content: "\25BE"; }
    .group-action { display: inline-block; line-height: 1; }
    .to-band::after { content: "\2197"; margin-inline-start: .22rem; }
    table.matrix th .group-action { font-size: .78em; padding: .04rem .24rem; margin-inline-start: .3rem; }
    tr.detail > td { background: var(--alt-row); box-shadow: inset 3px 0 var(--accent); padding: .1rem .75rem .55rem; }
    body.js tr.detail:not(.open) { display: none; }
    body.js tr.detail > td > details > summary { display: none; }
    table.compact thead th { position: static; }
    tr.group > td.name { font-weight: 600; }
    .depth1 { padding-left: 1rem; } .depth2 { padding-left: 2rem; } .depth3 { padding-left: 3rem; }
    table.matrix th[scope="row"] { position: sticky; left: 0; background: var(--surface); white-space: nowrap; }

    ul.toc { list-style: none; display: flex; flex-wrap: wrap; gap: .35rem 1.1rem; padding: 0; margin: .6rem 0; }
    dl.facts { display: grid; grid-template-columns: max-content 1fr; gap: .2rem .8rem; margin: .4rem 0 1rem; }
    dl.facts dt { color: var(--muted); }
    dl.facts dd { margin: 0; overflow-wrap: anywhere; }

    details { margin: .5rem 0; }
    summary { cursor: pointer; font-weight: 650; }
    /* A band's summary is the handle, so it is drawn like one: a full-width bar with room to hit and an answer to hovering it. */
    details.band { margin-top: .75rem; border: 1px solid var(--line); border-radius: .4rem; padding: .35rem .5rem .55rem; }
    details.band > summary { padding: .28rem .4rem; border-radius: .3rem; }
    details.band > summary:hover { background: var(--selected); }
    details.charts { margin-top: .6rem; border: 0; padding: 0; }
    details.charts[open] { border: 1px solid var(--line); border-radius: .4rem; padding: .5rem .65rem; }
    details.charts > summary, details.band > summary { color: var(--link); }
    figure.chart { margin: .65rem 0 1rem; }
    figcaption { margin-bottom: .35rem; }
    figure.chart svg { width: 100%; height: auto; display: block; background: var(--surface); outline: 1px solid var(--line); border-radius: .35rem; }
    /* Both palettes recolour the inline SVG marks through currentColor. */
    .icon-defs { display: none; }
    .icon { width: .85em; height: .85em; fill: currentColor; vertical-align: -.02em; margin-inline-end: .3rem; }
    line.grid { stroke: var(--line); stroke-width: 1; }
    text.axis { font-size: 9px; fill: var(--muted); }
    path.series { stroke-width: 1.4; }
    path.series.aggregate { stroke-width: 2.2; }
    ul.legend { list-style: none; display: flex; flex-wrap: wrap; gap: .2rem 1rem; padding: 0; margin: .45rem 0 0; }
    button.swatch { border: 1px solid var(--line); border-radius: .3rem; color: var(--ink); background: var(--surface);
      padding: .2rem .4rem; cursor: pointer; font: inherit; vertical-align: middle; }
    button.swatch span { display: inline-block; width: 12px; height: 12px; border-radius: 3px; }
    button.swatch.off { opacity: .55; text-decoration: line-through; }
    body:not(.js) button.swatch { pointer-events: none; }
    .charts > summary { display: inline-block; border: 1px solid var(--control-line); border-radius: .3rem; padding: .3rem .6rem; }
    .charts > summary::after { content: " \25BE"; }
    .charts[open] > summary::after { content: " \25B4"; }
    footer { margin: 1rem 0 0; padding: .65rem .15rem; color: var(--muted); font-size: .85rem; }

    @media print {
      html { background: #fff; }
      body { padding: 0; }
      header.report, main > .pane { border: 0; margin: 0; padding: .45rem 0; }
      /* Ink carries words, not pictures: every icon here has the same word printed beside it. */
      .theme-picker, nav.rail, .tools, .matrix-search, button.expander, .group-action, .icon { display: none !important; }
      button.swatch { border: 0; padding: 0; }
      thead th, table.matrix th[scope="row"] { position: static; }
      .scroll { max-height: none; overflow: visible; }
      svg { break-inside: avoid; }
      main > .pane[hidden] { display: block !important; }
      body.js tr.detail:not(.open) { display: table-row !important; }
      /* A filtered-out row stays out of print, even when all its disclosures have been opened. */
      tr[hidden], main > .pane tr.row[hidden] + tr.detail { display: none !important; }
      table, tr { break-inside: auto; }
    }
    """;
}
