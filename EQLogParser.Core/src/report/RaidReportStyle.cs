namespace EQLogParser;

internal static class RaidReportStyle
{
  // EQMenuIconBrush supplies the blue accents; combat time uses the app's green search-highlight family.
  // Dark is screen-only so print always inherits the readable light palette, including the chart series.
  internal const string Css = """
    :root {
      color-scheme: light;
      --surface: #fff; --header: #f0f4f8; --alt-row: #f7f9fc;
      --ink: #202b35; --muted: #526273; --line: #d7e0e8; --control-line: #8394a4;
      --accent: #3d7baf; --link: #245b89; --selected: #e2eef9; --share: #d5e7f7;
      --included: #216342; --excluded: #9b3734;
      --chart-1: #236ba6; --chart-2: #a65300; --chart-3: #257249; --chart-4: #ad3960; --chart-5: #7045a4;
      --chart-6: #08756e; --chart-7: #896500; --chart-8: #aa4835; --chart-9: #496c93; --chart-10: #5c761e;
      --chart-raid: #455366;
    }

    @media screen {
      :root[data-theme="dark"] {
        color-scheme: dark;
        --surface: #242424; --header: #303030; --alt-row: #292929;
        --ink: #e1e1e1; --muted: #b4bec8; --line: #41464b; --control-line: #727a83;
        --accent: #4f9fe2; --link: #96c9f4; --selected: #243c50; --share: #284459;
        --included: #a5dcb7; --excluded: #ffa9a5;
        --chart-1: #65b4f6; --chart-2: #ffb454; --chart-3: #7fd88f; --chart-4: #f47b9c; --chart-5: #b995fa;
        --chart-6: #5fdcd2; --chart-7: #ffd166; --chart-8: #ff8a5c; --chart-9: #9ecbff; --chart-10: #c2e59c;
        --chart-raid: #c3cbd5;
      }
    }

    html { background: var(--surface); color: var(--ink); scroll-padding-top: 44px; }
    body { margin: 0 auto; max-width: 1500px; padding: 0 18px 2rem; font: 14px/1.4 system-ui, sans-serif; }
    [hidden] { display: none !important; }
    a, a:visited { color: var(--link); text-underline-offset: .17em; }
    :focus-visible { outline: 2px solid var(--accent); outline-offset: 2px; }
    h1 { margin: 0; font-size: 17px; min-width: 0; overflow-wrap: anywhere; }
    h2 { margin: 0 0 .45rem; font-size: 1.32rem; }
    h4 { margin: .75rem 0 .35rem; font-size: .95rem; }
    .muted, figcaption, .note, .empty, .count, .pet-tag { color: var(--muted); }
    .note { max-width: 100ch; margin: .3rem 0 .65rem; }
    .total { margin: 0; color: var(--muted); white-space: nowrap; font-variant-numeric: tabular-nums; }
    .total strong { color: var(--ink); margin-inline-start: .3rem; }
    .help-block { color: var(--muted); }
    .help-block > summary { color: var(--link); }
    .help-block p { margin: .4rem 0; }
    header.report { position: relative; z-index: 5; display: flex; align-items: center; gap: 16px; min-height: 49px;
      border-bottom: 1px solid var(--line); padding: 4px 0; box-sizing: border-box; }
    .report-meta { margin: 0; color: var(--muted); font-size: 13px; white-space: nowrap; }
    .raid-details { margin-inline-start: auto; }
    .raid-details > summary, .theme-toggle { color: var(--link); font: inherit; font-size: 13px; }
    .raid-details > summary { white-space: nowrap; }
    .filter-indicator { font-weight: 600; }
    .theme-toggle { padding: 4px 6px; border: 0; background: transparent; cursor: pointer; white-space: nowrap; }
    .theme-toggle[aria-pressed="true"] { background: var(--selected); }
    .phone-theme { display: none; }
    .raid-facts, .more ul, .column-options { background: var(--surface); border: 1px solid var(--line);
      box-shadow: 0 4px 12px #0002; border-radius: 4px; }
    .raid-facts { position: absolute; right: 0; top: 100%; box-sizing: border-box; width: min(100%, 34rem);
      max-height: calc(100dvh - 5rem); overflow: auto; padding: .8rem 1rem; }
    .raid-facts .facts { margin: .2rem 0; }
    .raid-facts h2 { margin: .9rem 0 .45rem; font-size: 1rem; }
    .raid-facts p { margin: .75rem 0 0; font-size: 13px; }
    .raid-settings { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); align-items: start; gap: .55rem .9rem; }
    .raid-setting-group:first-child { grid-row: span 2; }
    .raid-setting-group h3 { margin: 0; padding: .28rem .45rem; background: var(--header); font-size: 13px; }
    .raid-setting-group dl, .raid-setting-group dd { margin: 0; }
    .raid-setting-group dl > div { display: flex; justify-content: space-between; align-items: baseline; gap: .4rem;
      padding: .27rem .45rem; border-bottom: 1px solid var(--line); }
    .raid-setting-group dd { font-size: 12px; white-space: nowrap; }
    .raid-setting-group dd > span { display: inline-block; width: 1em; margin-inline-end: .22em; text-align: center; }
    .raid-setting-group .included { color: var(--included); }
    .raid-setting-group .excluded { color: var(--excluded); font-weight: 650; }
    .raid-setting-group .included > span::before { content: "\2713"; }
    .raid-setting-group .excluded > span::before { content: "\00D7"; }

    nav.rail { position: sticky; top: 0; z-index: 4; display: flex; align-items: center; height: 44px;
      box-sizing: border-box; background: var(--surface); border-bottom: 1px solid var(--control-line); }
    nav.rail ul { display: flex; list-style: none; padding: 0; margin: 0; }
    nav.rail > ul.support { margin-inline-start: 9px; padding-inline-start: 9px; position: relative; }
    nav.rail > ul.support::before { content: ''; position: absolute; inset: 12px auto 12px 0; border-left: 1px solid var(--line); }
    nav.rail a, .more > summary { display: flex; gap: .25em; align-items: center; height: 44px; padding: 0 15px;
      box-sizing: border-box; border-bottom: 3px solid transparent; text-decoration: none; white-space: nowrap;
      color: var(--muted); font-weight: 600; }
    nav.rail :is(a:hover, a[aria-current], .more.current > summary) { color: var(--link); }
    nav.rail :is(a[aria-current], .more.current > summary) { border-bottom-color: var(--accent); font-weight: 700; }
    .more { display: none; margin: 0 0 0 auto; }
    nav.rail .more ul { position: absolute; top: 100%; right: 0; display: block; }
    .more a:hover { background: var(--selected); }
    main > .pane { padding-top: .65rem; }
    main > .pane:has(.summary-board) { padding-top: 0; }
    body.js .board-heading { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); }
    .pane, details.band, details.charts { scroll-margin-top: .4rem; }

    .board-toolbar, .tools, .matrix-search:not([hidden]) { display: flex; flex-wrap: wrap; align-items: center; gap: .55rem; }
    .board-toolbar { min-height: 52px; padding: .35rem 0; box-sizing: border-box; font-size: 13px; }
    .board-toolbar > .tools { flex: 1; }
    .dps-views { display: inline-flex; border: 1px solid var(--control-line); border-radius: 4px; }
    .dps-views a { padding: .34rem .58rem; text-decoration: none; font-weight: 600; }
    .dps-views a + a { border-inline-start: 1px solid var(--control-line); }
    .dps-views a:hover, .dps-views a[aria-current] { background: var(--selected); }
    .dps-views a[aria-current] { box-shadow: inset 0 -2px var(--accent); }
    .tools input[type="search"] { margin-inline-start: auto; width: min(100%, 198px); }
    .tools .count, .sort-note { white-space: nowrap; }
    .sort-note { color: var(--muted); }
    .pane > .tools, .matrix-search { margin: .6rem 0; }
    .matrix-search label { color: var(--muted); }
    input, select, .tools button, .columns > summary { font: inherit; max-width: 100%; padding: 6px 9px; color: var(--ink);
      background: var(--surface); border: 1px solid var(--control-line); border-radius: 4px; box-sizing: border-box; }
    .tools button, .columns > summary { color: var(--link); font-weight: 600; cursor: pointer; white-space: nowrap; }
    .tools button:hover, .columns > summary:hover, .chart-toggle[aria-expanded="true"] { background: var(--selected); }
    .columns { position: relative; margin: 0; }
    .columns > summary, .raid-details > summary { display: block; }
    :is(.columns, .more) > summary::after { content: "\25BE"; margin-inline-start: .3em; }
    :is(.columns, .more)[open] > summary::after { content: "\25B4"; }
    .column-options { position: absolute; right: 0; top: calc(100% + 3px); z-index: 3; padding: .35rem;
      min-width: max-content; max-height: 55dvh; overflow: auto; }
    .column-options label { display: block; padding: .32rem .55rem; cursor: pointer; }
    .column-options label:hover { background: var(--selected); }

    .scroll, body:not(.js) .summary-scroll { overflow-x: auto; border: 1px solid var(--line); }
    .scroll, .summary-scroll.wide-table { overflow: auto; max-height: 74vh; }
    table { border-collapse: separate; border-spacing: 0; width: 100%; font-variant-numeric: tabular-nums; }
    th, td { border-bottom: 1px solid var(--line); padding: .33rem .55rem; text-align: left; vertical-align: top; }
    thead th { position: sticky; top: 0; background: var(--header); white-space: nowrap; z-index: 2; }
    tbody > tr:last-child > :is(th, td) { border-bottom: 0; }
    tbody > tr.row:where(:nth-child(even of tr.row)) { background: var(--alt-row); }
    tbody > tr.row.expanded { background: var(--selected); }
    body.js thead th.sort { cursor: pointer; }
    body.js thead th.sort:hover { background: var(--selected); }
    body.js thead th.sort:not([aria-sort])::after { content: " \2195"; color: var(--muted); visibility: hidden; }
    body.js thead th.sort:is(:hover, :focus-visible)::after { visibility: visible; }
    /*
     * A dotted header word means the browser holds its definition in a tooltip. Marking the cell (not a nested element) keeps the
     * header's text plain, and the sort arrow is reset so it does not wear the underline too.
     */
    thead th.has-help { text-decoration: underline dotted var(--muted); text-decoration-skip-ink: none; text-underline-offset: .22em; }
    thead th.has-help::after { text-decoration: none; }
    thead th.sort:focus-visible { outline-offset: -2px; }
    thead th[aria-sort] { background: var(--selected); color: var(--link); }
    thead th[aria-sort="ascending"]::after { content: " \2191"; }
    thead th[aria-sort="descending"]::after { content: " \2193"; }
    td.num, th.num, .rank { text-align: right; }
    td.rank { color: var(--muted); }
    .summary-board > thead > tr > th { top: 44px; border-top: 1px solid var(--line); font-size: 13px; }
    :is(.wide-table, body:not(.js)) .summary-board > thead > tr > th { top: 0; }
    .summary-board > :is(thead, tbody) > tr > :is(th, td) { box-sizing: border-box; padding: 0 12px; height: 31px; vertical-align: middle; }
    .summary-board > thead > tr > th { height: 34px; }
    .summary-board > tbody > tr.detail > td { padding: .1rem .75rem .55rem; }
    .summary-board :is(tr.detail, tr.detail [id]) { scroll-margin-top: 3.5rem; }
    .summary-board :is(th,td).rank { width: 40px; box-sizing: border-box; }
    .summary-board > thead th.name { width: 21%; }
    :is(#damage, #tanking, #groups) .summary-board > thead th.amount, #healing .summary-board > thead th.rate { width: 17%; }
    .summary-board td.name { overflow-wrap: anywhere; }
    :is(#damage, #tanking, #groups) .summary-board td.amount, #healing .summary-board td.rate { position: relative; isolation: isolate; font-weight: 700; }
    td.amount .bar { position: absolute; inset: 4px auto 4px 2px; max-width: calc(100% - 4px); background: var(--share); z-index: -1; }
    .pet-tag { font-size: .85em; font-weight: 400; }
    :is(button.expander, button.contributors-toggle) { width: 100%; text-align: left; padding: .3rem 0; color: var(--link);
      font: inherit; font-weight: 650; background: transparent; border: 0; cursor: pointer; overflow-wrap: anywhere; }
    :is(button.expander, button.contributors-toggle):hover:not(:disabled) { text-decoration: underline; }
    :is(button.expander, button.contributors-toggle):disabled { color: inherit; font-weight: inherit; cursor: inherit; }
    .expander-icon { display: inline-block; width: .4em; height: .4em; margin: 0 .7em .1em .08em;
      border: solid var(--accent); border-width: 0 1.5px 1.5px 0; transform: rotate(-45deg); }
    .expander[aria-expanded="true"] .expander-icon, .contributors-toggle[aria-expanded="true"] .expander-icon { transform: rotate(45deg); }
    button:disabled .expander-icon { display: none; }
    .name-actions { display: flex; flex-wrap: wrap; align-items: center; gap: 0 .55rem; }
    .name-actions button { width: auto; max-width: 100%; }
    .name-actions .summary-details, .name-actions .group-action { padding: .16rem .34rem; font-size: .82em; font-weight: 500; }
    .name-actions .summary-details { border: 1px solid var(--line); border-radius: 4px; background: var(--surface); }
    .summary-details[aria-expanded="true"] { background: var(--selected); }
    tr.contributor { background: var(--alt-row); }
    tr.contributor > td.rank { box-shadow: inset 2px 0 var(--line); }
    body.js tr.contributor:not(.open) { display: none; }
    .summary-board > tbody > tr.contributor > td.name { padding-inline-start: 1.35rem; }
    .group-action { border: 1px solid var(--line); border-radius: .3rem; background: var(--surface);
      color: var(--link); cursor: pointer; padding: .14rem .38rem; font: inherit; text-decoration: none; }
    .group-action:hover { background: var(--selected); }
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
    td.specials { overflow-wrap: anywhere; }
    .death-time { white-space: nowrap; }
    .death-activity { table-layout: fixed; }
    .death-activity thead th { white-space: normal; }
    .death-activity thead th:first-child { width: 5rem; }
    .death-activity td { overflow-wrap: anywhere; }
    .death-result { background: var(--selected); }
    .death-message { font-weight: 650; }
    .death-entry + .death-entry { margin-top: .25rem; }
    .death-log tr.detail details { overflow-x: auto; }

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
    body.js details.charts:not([open]), body.js details.charts > summary { display: none; }
    details.charts[open] { border: 1px solid var(--line); border-radius: .4rem; padding: .5rem .65rem; }
    details.charts > summary, details.band > summary { color: var(--link); }
    figure.chart { display: grid; grid-template-columns: clamp(10rem, 20vw, 15rem) minmax(0, 1fr);
      align-items: start; gap: .45rem .9rem; margin: .65rem 0 1rem; }
    figure.chart > figcaption { grid-column: 1 / -1; }
    figure.chart svg { width: 100%; height: auto; display: block; background: var(--surface); outline: 1px solid var(--line); border-radius: .35rem; }
    /* Both palettes recolour the inline SVG marks through currentColor. */
    .icon-defs { display: none; }
    .icon { width: .85em; height: .85em; fill: currentColor; vertical-align: -.02em; margin-inline-end: .3rem; }
    line.grid { stroke: var(--line); stroke-width: 1; }
    text.axis { font-size: 9px; fill: var(--muted); }
    path.series { stroke-width: 1.4; }
    path.series.aggregate { stroke-width: 2.2; }
    ul.legend { list-style: none; display: grid; gap: .28rem .65rem; padding: 0; margin: 0; }
    button.swatch { display: grid; grid-template-columns: 12px minmax(0, 1fr) max-content; align-items: center; gap: .35rem;
      width: 100%; text-align: left; border: 1px solid var(--line); border-radius: .3rem; color: var(--ink);
      background: var(--surface); padding: .2rem .4rem; cursor: pointer; font: inherit; overflow-wrap: anywhere; }
    .swatch-colour { height: 12px; border-radius: 3px; }
    .swatch-total { color: var(--muted); font-size: .85em; font-variant-numeric: tabular-nums; }
    button.swatch[aria-pressed="true"] { background: var(--header); }
    button.swatch.off .swatch-colour { opacity: .5; }
    button.swatch.off .swatch-name { color: var(--muted); text-decoration: line-through; }
    body:not(.js) button.swatch { pointer-events: none; }
    .charts > summary { display: inline-block; border: 1px solid var(--control-line); border-radius: .3rem; padding: .3rem .6rem; }
    .charts > summary::after { content: " \25BE"; }
    .charts[open] > summary::after { content: " \25B4"; }

    @media screen and (max-width: 900px) {
      nav.rail > ul.support { display: none; }
      .more { display: block; }
    }

    @media screen and (max-width: 800px) {
      body { padding-inline: 8px; }
      header.report { min-height: 44px; gap: 8px; flex-wrap: wrap; }
      h1 { font-size: 15px; }
      .report-meta, .raid-details > summary { font-size: 12px; }
      .filter-indicator { display: block; font-size: 11px; text-align: right; }
      .wide-meta, .desktop-theme { display: none; }
      .phone-theme { display: inline-block; margin-top: .4rem; padding-inline: 0; }
      nav.rail a, .more > summary { padding-inline: clamp(4px, 2.2vw, 12px); font-size: 13px; }
      .board-toolbar { min-height: 48px; }
      .board-toolbar .total, .board-toolbar .count:not(.filtered) { display: none; }
      .board-toolbar .tools { gap: .35rem; }
      .board-toolbar .tools > input[type="search"] { width: min(35vw, 170px); }
      .board-toolbar .tools > select { max-width: 9rem; }
      .tools :is(button, input, select), .columns > summary { font-size: 13px; padding-inline: 7px; }
      .compact-columns .summary-board { table-layout: fixed; }
      .summary-board > :is(thead, tbody) > tr > :is(th, td) { height: 37px; padding-inline: 4px; font-size: 13px; }
      .summary-board :is(th,td).rank { width: 24px; }
      .summary-board > thead th.name { width: 37%; }
      #damage .compact-columns .summary-board > thead th.name { width: 42%; }
      :is(#damage, #tanking, #groups) .summary-board > thead th.amount, #healing .summary-board > thead th.rate { width: 28%; }
      #groups .compact-columns .summary-board > thead th.amount { width: 35%; }
      #groups .compact-columns td.amount { font-size: clamp(11px, 3.08vw, 13px); }
      .name-actions { gap: 0 .25rem; }
      .summary-board > tbody > tr.contributor > td.name { padding-inline-start: .75rem; }
      .compact-columns .summary-board > tbody > tr > td.num { overflow-wrap: anywhere; }
      .summary-board > tbody > tr.detail details { overflow-x: auto; }
      .summary-board .compact { min-width: 420px; }
      .death-log .board { table-layout: fixed; }
      .death-log .board > tbody > tr.row > td { white-space: normal; overflow-wrap: anywhere; }
      .death-activity :is(th,td) { padding-inline: .3rem; overflow-wrap: anywhere; font-size: 13px; }
      .death-activity thead th:first-child { width: 4rem; }
    }

    @media screen and (max-width: 640px) {
      .dps-views ~ .tools { flex-basis: 100%; }
      figure.chart { grid-template-columns: minmax(0, 1fr); }
      ul.legend { grid-template-columns: repeat(auto-fit, minmax(min(100%, 9rem), 1fr)); }
    }

    @media screen and (max-width: 500px) {
      .raid-settings { grid-template-columns: minmax(0, 1fr); }
      .raid-setting-group:first-child { grid-row: auto; }
    }

    @media print {
      html { background: #fff; }
      body { padding: 0; }
      header.report, main > .pane { display: block; border: 0; margin: 0; padding: .45rem 0; }
      .raid-facts { position: static; width: auto; max-height: none; overflow: visible; border: 0; box-shadow: none; }
      .raid-setting-group { break-inside: avoid; }
      .raid-details::details-content { content-visibility: visible; }
      body.js .board-heading { position: static; width: auto; height: auto; overflow: visible; clip-path: none; }
      .theme-toggle, nav.rail, .dps-views, .tools, .matrix-search, .group-action, .summary-details, .icon, .expander-icon {
        display: none !important;
      }
      button.expander, button.swatch { border: 0; padding: 0; color: inherit; }
      thead th, table.matrix th[scope="row"] { position: static; }
      .scroll, .summary-scroll, .summary-scroll.wide-table, .death-log tr.detail details { max-height: none; overflow: visible; }
      svg { break-inside: avoid; }
      main > .pane[hidden] { display: block !important; }
      /* Filtering marks the band itself, even when contributor rows sit between it and the owner. */
      body.js :is(tr.detail, tr.contributor):not([hidden]) { display: table-row !important; }
      table, tr { break-inside: auto; }
    }
    """;
}
