namespace EQLogParser;

internal static class RaidReportScript
{
  // Enhance the rendered markup without putting log values into JavaScript source.
  internal const string Source = """
    (function () {
      'use strict';
      var body = document.body;
      body.classList.add('js');

      function each(list, action) { Array.prototype.forEach.call(list, action); }

      var panes = document.querySelectorAll('main > .pane');
      var rail = document.querySelectorAll('.rail a');
      var resetFilters = new Map();
      var focusBoardSwitch = false;

      var themes = document.querySelectorAll('.theme-toggle');
      each(themes, function (theme) {
        theme.addEventListener('click', function () {
          var dark = document.documentElement.dataset.theme !== 'dark';
          document.documentElement.dataset.theme = dark ? 'dark' : 'light';
          each(themes, function (toggle) { toggle.setAttribute('aria-pressed', String(dark)); });
        });
        theme.hidden = false;
      });

      var more = document.querySelector('.more');
      var popovers = document.querySelectorAll('.raid-details, .more, .columns');
      document.addEventListener('click', function (event) {
        each(popovers, function (detail) { if (!detail.contains(event.target)) detail.open = false; });
        if (event.target.closest('.more a')) {
          more.open = false;
          more.querySelector('summary').focus({ preventScroll: true });
        }
      });
      document.addEventListener('keydown', function (event) {
        if (event.key !== 'Escape') return;
        var detail = event.target.closest('.raid-details[open], .more[open], .columns[open]');
        if (!detail) return;
        detail.open = false;
        detail.querySelector('summary').focus();
      });

      function show(pane) {
        each(panes, function (other) { other.hidden = other !== pane; });
        var destination = '#' + (pane.dataset.rail || pane.id);
        each(rail, function (link) {
          var on = link.getAttribute('href') === destination;
          if (on) { link.setAttribute('aria-current', 'page'); } else { link.removeAttribute('aria-current'); }
        });
        more.classList.toggle('current', !!more.querySelector('[aria-current]'));
      }

      function bandOf(row) {
        var id = row.getAttribute('data-band');
        return id ? document.getElementById(id) : null;
      }

      function eachContributor(row, action) {
        for (var item = row.nextElementSibling; item && item.classList.contains('contributor'); item = item.nextElementSibling) {
          action(item);
        }
      }

      function openBand(row, open) {
        var band = bandOf(row);
        if (!band || band.hidden) return;
        row.classList.toggle('expanded', open);
        band.classList.toggle('open', open);
        each(band.querySelectorAll('details'), function (detail) { detail.open = open; });
        var button = row.querySelector('.expander');
        if (button) button.setAttribute('aria-expanded', String(open));
      }

      function fromHash() {
        var target = document.getElementById(location.hash.slice(1));
        var pane = target && target.closest('.pane');
        show(pane || panes[0]);
        // The switch that was clicked is now hidden; keep focus in the visible switch instead.
        var activeSwitch = focusBoardSwitch && pane && pane.querySelector('.board-views [aria-current]');
        focusBoardSwitch = false;
        if (!pane || target === pane) {
          window.scrollTo(0, 0);
          if (activeSwitch) activeSwitch.focus({ preventScroll: true });
          return;
        }

        var band = target.closest('tr.detail');
        var owner = band && band.previousElementSibling;
        while (owner && owner.classList.contains('contributor')) owner = owner.previousElementSibling;
        if (owner && bandOf(owner) === band) {
          // A link to a filtered row clears only that destination pane's filters.
          if (owner.hidden && resetFilters.has(pane)) resetFilters.get(pane)();
          openBand(owner, true);
        }

        // A pane link selects the pane; only a link to a disclosure or its contents opens it.
        var detail = target.closest('details');
        if (detail) detail.open = true;
        if (pane.id === 'deaths' && owner) {
          // Bring the victim row below the sticky headers without pushing the Death Log toolbar offscreen.
          var scroll = owner.closest('.scroll');
          scroll.scrollTop += owner.getBoundingClientRect().top - scroll.getBoundingClientRect().top
            - scroll.clientTop - owner.closest('table').tHead.offsetHeight;
          window.scrollTo(0, 0);
          owner.querySelector('.expander').focus({ preventScroll: true });
        } else target.scrollIntoView({ block: 'start' });
      }

      // A link to the current fragment will not raise hashchange, even if its band was closed since the last visit.
      document.addEventListener('click', function (event) {
        if (event.defaultPrevented || event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return;
        var link = event.target.closest('a[href^="#"]');
        if (!link) return;
        if (link.closest('.board-views')) focusBoardSwitch = true;
        if (link.hash !== location.hash) return;
        event.preventDefault();
        fromHash();
      });
      window.addEventListener('hashchange', fromHash);

      each(document.querySelectorAll('.contributors-toggle'), function (button) {
        button.disabled = false;
        button.addEventListener('click', function () {
          var open = button.getAttribute('aria-expanded') !== 'true';
          button.setAttribute('aria-expanded', String(open));
          eachContributor(button.closest('tr.row'), function (row) { row.classList.toggle('open', open); });
        });
      });

      each(document.querySelectorAll('tr.row[data-band] .expander'), function (button) {
        button.hidden = false;
        button.disabled = false;
        button.addEventListener('click', function () {
          var row = button.closest('tr.row');
          openBand(row, !row.classList.contains('expanded'));
        });
      });

      // Sorting moves a row together with its contributors and breakdown.
      function groupsOf(tableBody) {
        var out = [];
        each(tableBody.rows, function (row) {
          if (row.classList.contains('row')) out.push([row]);
          else if (row.matches('.contributor, .detail') && out.length) out[out.length - 1].push(row);
        });
        return out;
      }

      function sortKey(header, row) {
        var cell = row.cells[header.cellIndex];
        if (!cell) return '';
        return header.classList.contains('name') && row.dataset.name
          ? row.dataset.name : (cell.getAttribute('data-sort') || cell.textContent.trim());
      }

      each(document.querySelectorAll('table.sortable'), function (table) {
        var tableBody = table.tBodies[0];
        if (!tableBody) return;
        var headers = table.tHead ? table.tHead.querySelectorAll('th.sort') : [];

        each(headers, function (header) {
          header.tabIndex = 0;
          header.addEventListener('click', function (event) { if (!event.target.closest('a')) sort(header); });
          header.addEventListener('keydown', function (event) {
            if (event.target !== header) return;
            if (event.key === 'Enter' || event.key === ' ' || event.key === 'Spacebar') { event.preventDefault(); sort(header); }
          });
        });

        function sort(header) {
          var prior = header.getAttribute('aria-sort');
          var up = prior === 'descending' || ((!prior || prior === 'none') && !header.classList.contains('num'));
          each(headers, function (other) { other.removeAttribute('aria-sort'); });
          header.setAttribute('aria-sort', up ? 'ascending' : 'descending');

          var order = groupsOf(tableBody);
          order.forEach(function (group, index) { group.index = index; });

          function compare(a, b) {
            var left = sortKey(header, a[0]), right = sortKey(header, b[0]);
            var result;
            if (/^-?[0-9]+$/.test(left) && /^-?[0-9]+$/.test(right)) {
              var bl = BigInt(left), br = BigInt(right);
              result = bl < br ? -1 : (bl > br ? 1 : 0);
            } else {
              result = String(left).localeCompare(String(right));
            }
            if (result === 0 && table.classList.contains('summary-board')) {
              // Keep the original rank as the tie-break in either direction, independent of previous sorts.
              return Number(a[0].cells[0].dataset.sort) - Number(b[0].cells[0].dataset.sort);
            }
            return result === 0 ? a.index - b.index : (up ? result : -result);
          }

          order.sort(compare);

          // Sort off-document to avoid laying out the table for each moved row.
          var host = tableBody.parentNode, after = tableBody.nextSibling;
          host.removeChild(tableBody);
          order.forEach(function (group) { group.forEach(function (row) { tableBody.appendChild(row); }); });
          host.insertBefore(tableBody, after || null);
          table.dispatchEvent(new Event('sortchange'));
        }
      });

      // Rank, name, rate and amount stay. Use the same breakpoint as the compact stylesheet.
      var compact = window.matchMedia('(max-width: 800px)');
      var layoutColumns = [];
      each(document.querySelectorAll('.summary-board'), function (table) {
        var host = table.parentElement;
        var pane = table.closest('.pane');
        var columns = pane.querySelectorAll('[data-column]');
        var note = pane.querySelector('.sort-note');
        var choices = new Map();
        var rows = table.tBodies[0].querySelectorAll('tr.row, tr.contributor');
        var bands = table.tBodies[0].querySelectorAll('tr.detail > td');
        var header = table.tHead.rows[0];

        function layout(print) {
          var shown = header.cells.length;
          each(columns, function (option) {
            var i = Number(option.dataset.column);
            var visible = print || (choices.has(i) ? choices.get(i) : !compact.matches);
            option.checked = visible;
            header.cells[i].hidden = !visible;
            each(rows, function (row) { row.cells[i].hidden = !visible; });
            if (!visible) shown--;
          });
          each(bands, function (cell) { cell.colSpan = shown; });
          var showingOptional = shown > header.cells.length - columns.length;
          host.classList.toggle('compact-columns', !print && compact.matches && !showingOptional);
          describeSort();
        }

        function describeSort() {
          var active = header.querySelector('th[aria-sort][hidden]');
          note.hidden = !active;
          note.textContent = active ? 'Sorted by ' + active.textContent.trim() + ' (' + active.getAttribute('aria-sort') + ')' : '';
        }
        table.addEventListener('sortchange', describeSort);

        // Use page scrolling unless the visible columns actually need their own horizontal scrollbar.
        if (typeof ResizeObserver === 'function') {
          var size = new ResizeObserver(function () {
            if (!beforePrint) host.classList.toggle('wide-table', table.offsetWidth > host.offsetWidth);
          });
          size.observe(host);
          size.observe(table);
        }

        each(columns, function (option) {
          option.addEventListener('change', function () {
            choices.set(Number(option.dataset.column), option.checked);
            layout(false);
          });
        });
        layoutColumns.push(layout);
        layout(false);
      });
      compact.addEventListener('change', function () {
        if (!beforePrint) layoutColumns.forEach(function (layout) { layout(false); });
      });

      // Filter only the board's own rows; a spell matrix has its own search and no pane-wide filter.
      each(panes, function (pane) {
        var tools = pane.querySelector('.tools');
        var table = pane.querySelector('table.board');
        if (!tools || !table) return;
        var search = tools.querySelector('[data-filter="name"]');
        var klass = tools.querySelector('[data-filter="class"]');
        var count = tools.querySelector('[data-role="filter-count"]');
        var clear = tools.querySelector('.clear-filters');
        var allRows = count.textContent;
        tools.hidden = false;

        function apply() {
          var query = search.value.trim().toLowerCase();
          var want = klass ? klass.value : '';
          var shown = 0, total = 0;
          each(table.tBodies[0].rows, function (row) {
            if (!row.classList.contains('row')) return;
            total++;
            var name = row.getAttribute('data-name') || row.cells[0].textContent.trim().toLowerCase();
            var keep = name.includes(query) && (!want || row.getAttribute('data-class') === want);
            var band = bandOf(row);
            if (band) {
              if (!keep && !band.hidden) openBand(row, false);
              band.hidden = !keep;
            }
            row.hidden = !keep;
            eachContributor(row, function (contributor) { contributor.hidden = !keep; });
            if (keep) shown++;
          });
          var filtered = !!(query || want);
          count.classList.toggle('filtered', filtered);
          count.textContent = filtered ? (shown ? shown + ' of ' + total + ' rows' : 'No matches') : allRows;
          clear.hidden = !filtered;
        }

        search.addEventListener('input', apply);
        if (klass) klass.addEventListener('change', apply);
        function reset() {
          search.value = '';
          if (klass) klass.value = '';
          apply();
        }
        resetFilters.set(pane, reset);
        clear.addEventListener('click', function () { reset(); search.focus(); });
      });
      fromHash();

      each(document.querySelectorAll('.matrix-search'), function (search) {
        var table = search.parentNode.querySelector('table');
        var spells = search.querySelector('.spell-search');
        var players = search.querySelector('.actor-search');
        if (!table || !spells || !players) return;
        var actorHeaders = table.querySelectorAll('th.actor');
        search.hidden = false;
        spells.addEventListener('input', function () {
          var query = spells.value.trim().toLowerCase();
          each(table.tBodies[0].rows, function (row) { row.hidden = !row.cells[0].textContent.toLowerCase().includes(query); });
        });
        players.addEventListener('input', function () {
          var query = players.value.trim().toLowerCase();
          var rows = Array.prototype.slice.call(table.tBodies[0].rows);
          each(actorHeaders, function (cell) {
            var hide = !cell.querySelector('.actor-name').textContent.toLowerCase().includes(query);
            cell.hidden = hide;
            rows.forEach(function (row) { row.cells[cell.cellIndex].hidden = hide; });
          });
        });
      });

      each(document.querySelectorAll('figure.chart'), function (figure) {
        var lines = [];
        each(figure.querySelectorAll('.series-toggle'), function (toggle) {
          var path = figure.querySelector('path.series[data-series="' + toggle.dataset.series + '"]');
          if (!path) return;
          lines.push({ toggle: toggle, path: path, peak: BigInt(path.dataset.peak) });
          toggle.disabled = false;
        });
        if (!lines.length) return;

        var axis = figure.querySelector('.rate-axis');
        var ticks = axis.querySelectorAll('text');
        var empty = figure.querySelector('.chart-empty');
        figure.addEventListener('change', function () {
          var highest = null;
          lines.forEach(function (line) {
            line.path.setAttribute('visibility', line.toggle.checked ? 'visible' : 'hidden');
            if (line.toggle.checked && (!highest || line.peak > highest.peak)) highest = line;
          });
          axis.setAttribute('visibility', highest ? 'visible' : 'hidden');
          empty.setAttribute('visibility', highest ? 'hidden' : 'visible');
          if (!highest) return;

          each(ticks, function (label, tick) { label.textContent = highest.path.getAttribute('data-tick-' + tick); });
          lines.forEach(function (line) {
            if (!line.toggle.checked) return;
            var scale = Number(line.peak) / Number(highest.peak);
            line.path.setAttribute('transform', 'scale(1 ' + scale + ')');
          });
        });
      });

      // A closed disclosure prints as its summary line, so print opens them all and afterprint restores the screen.
      var beforePrint = null;
      window.addEventListener('beforeprint', function () {
        if (beforePrint) return;
        beforePrint = [];
        each(document.querySelectorAll('details'), function (detail) { beforePrint.push(detail.open); detail.open = true; });
        layoutColumns.forEach(function (layout) { layout(true); });
      });
      window.addEventListener('afterprint', function () {
        if (!beforePrint) return;
        var details = document.querySelectorAll('details');
        for (var i = 0; i < details.length && i < beforePrint.length; i++) details[i].open = beforePrint[i];
        beforePrint = null;
        layoutColumns.forEach(function (layout) { layout(false); });
      });
    })();
    """;
}
