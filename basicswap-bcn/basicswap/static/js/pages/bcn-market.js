// Bytecoin market panel (bcn-p2p, TEST VERSION). Data: /json/bcnmarkets.
(function () {
  'use strict';
  const $ = (id) => document.getElementById(id);
  let data = null;
  let chart = null;

  function esc(s) {
    return String(s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  }

  function price(v) {
    if (v === null || v === undefined || !isFinite(v)) return '—';
    if (v <= 0) return '0';
    if (v >= 1) return v.toFixed(2);
    return Number(v.toPrecision(3)).toFixed(Math.max(2, 2 - Math.floor(Math.log10(v))));
  }

  function usd(v) {
    if (v === null || v === undefined || !isFinite(v)) return '—';
    if (v === 0) return '$0';
    if (v < 1) return '$' + price(v);
    return '$' + v.toLocaleString(undefined, { maximumFractionDigits: 2 });
  }

  function ago(ts) {
    if (!ts) return 'never';
    const s = Date.now() / 1000 - ts;
    if (s < 90) return Math.round(s) + ' s ago';
    if (s < 5400) return Math.round(s / 60) + ' min ago';
    if (s < 172800) return Math.round(s / 3600) + ' h ago';
    return Math.round(s / 86400) + ' days ago';
  }

  function when(ts) {
    if (!ts) return '';
    return new Date(ts * 1000).toLocaleString();
  }

  function devCell(dev, level) {
    if (dev === null || dev === undefined) return '<span class="text-gray-400">—</span>';
    const cls = level === 'alert' ? 'text-red-500 font-semibold' : level === 'warn' ? 'text-yellow-500 font-semibold' : 'text-green-500';
    return `<span class="${cls}">${dev >= 0 ? '+' : ''}${dev.toFixed(1)}%</span>`;
  }

  function amount() {
    const v = parseFloat(($('bcnm-amount').value || '').replace(',', '.'));
    return isFinite(v) && v > 0 ? v : 0;
  }

  function renderAmount() {
    if (!data) return;
    const a = amount();
    const ref = data.reference && data.reference.price_usdt;
    $('bcnm-amount-usdt').textContent = ref ? usd(a * ref) + ' USDT' : '—';
    document.querySelectorAll('[data-bcnm-price]').forEach((el) => {
      const p = parseFloat(el.getAttribute('data-bcnm-price'));
      el.textContent = isFinite(p) ? usd(a * p) : '—';
    });
  }

  function render() {
    const r = data.reference || {};
    $('bcnm-ref').textContent = r.price_usdt ? price(r.price_usdt) + ' USDT' : '—';
    $('bcnm-basis').innerHTML = esc(r.basis || '') + (r.indicative ? ' <span class="ml-1 px-1.5 py-0.5 rounded bg-yellow-500 text-white">indicative</span>' : '');
    $('bcnm-vol24').textContent = usd(data.volume_24h_usdt);
    $('bcnm-vol7').textContent = usd(data.volume_7d_usdt);
    const cg = data.coingecko;
    $('bcnm-cg').innerHTML = cg ? `${price(cg.price_usd)} USD ${devCell(cg.deviation_pct, cg.level)}` : '—';
    $('bcnm-updated').textContent = 'Updated ' + ago(data.updated_at) + ' (' + when(data.updated_at) + ')';

    const w = data.warnings || [];
    // Inline colours: BasicSwap ships a prebuilt Tailwind without most colour variants
    const dark = document.documentElement.classList.contains('dark');
    const style = (lvl) => lvl === 'alert'
      ? (dark ? 'background:#7f1d1d;color:#fee2e2;border-left:4px solid #ef4444' : 'background:#fee2e2;color:#7f1d1d;border-left:4px solid #ef4444')
      : (dark ? 'background:#422006;color:#fef3c7;border-left:4px solid #f59e0b' : 'background:#fef3c7;color:#713f12;border-left:4px solid #f59e0b');
    $('bcnm-warnings').innerHTML = w.map((x) =>
      `<div class="px-3 py-2 rounded-md text-sm" style="${style(x.level)}">${x.level === 'alert' ? '⛔' : '⚠'} ${esc(x.text)}</div>`
    ).join('');

    const rows = (data.markets || []).map((m) => `
      <tr class="border-t border-gray-200 dark:border-gray-400">
        <td class="py-2 pr-4"><a class="text-blue-500 hover:underline" href="${esc(m.url)}" target="_blank" rel="noopener noreferrer">${esc(m.exchange)}</a></td>
        <td class="py-2 pr-4">${esc(m.pair)}${m.active ? '' : ' <span class="text-xs text-gray-400">idle</span>'}</td>
        <td class="py-2 pr-4 text-right monospace">${m.last !== null ? price(m.last) + ' ' + esc(m.quote) : '—'}</td>
        <td class="py-2 pr-4 text-right monospace font-semibold">${price(m.price_usdt)}</td>
        <td class="py-2 pr-4 text-right monospace">${price(m.bid_usdt)} / ${price(m.ask_usdt)}${m.spread_pct !== null ? `<div class="text-xs text-gray-400">spread ${m.spread_pct.toFixed(0)}%</div>` : ''}</td>
        <td class="py-2 pr-4 text-right monospace">${usd(m.volume_24h_usdt)}</td>
        <td class="py-2 pr-4 text-right monospace">${usd(m.volume_7d_usdt)}<div class="text-xs text-gray-400">${Math.round(m.volume_7d_bcn).toLocaleString()} BCN</div></td>
        <td class="py-2 pr-4" title="${esc(when(m.last_trade_at))}">${ago(m.last_trade_at)}</td>
        <td class="py-2 pr-4 text-right">${devCell(m.deviation_pct, m.level)}</td>
        <td class="py-2 pr-4 text-right monospace" data-bcnm-price="${m.price_usdt ?? ''}"></td>
      </tr>`);
    if (cg) {
      rows.push(`
      <tr class="border-t border-gray-200 dark:border-gray-400 text-gray-500 dark:text-gray-300">
        <td class="py-2 pr-4"><a class="text-blue-500 hover:underline" href="${esc(cg.url)}" target="_blank" rel="noopener noreferrer">CoinGecko</a></td>
        <td class="py-2 pr-4">aggregate, USD</td>
        <td class="py-2 pr-4 text-right">—</td>
        <td class="py-2 pr-4 text-right monospace">${price(cg.price_usd)}</td>
        <td class="py-2 pr-4 text-right">—</td>
        <td class="py-2 pr-4 text-right monospace">${usd(cg.volume_24h_usd)}</td>
        <td class="py-2 pr-4 text-right">—</td>
        <td class="py-2 pr-4" title="${esc(when(cg.updated_at))}">updated ${ago(cg.updated_at)}</td>
        <td class="py-2 pr-4 text-right">${devCell(cg.deviation_pct, cg.level)}</td>
        <td class="py-2 pr-4 text-right monospace" data-bcnm-price="${cg.price_usd ?? ''}"></td>
      </tr>`);
    }
    $('bcnm-rows').innerHTML = rows.join('') || '<tr><td colspan="10" class="py-3 text-gray-500">No market data</td></tr>';
    $('bcnm-errors').textContent = (data.errors || []).length ? 'Source errors: ' + data.errors.join('; ') : '';
    renderAmount();
    renderChart();
  }

  function renderChart() {
    if (typeof Chart === 'undefined') return;
    const colors = ['#3b82f6', '#f59e0b', '#10b981', '#ef4444'];
    const sets = [];
    if ((data.coingecko_chart || []).length) {
      sets.push({ label: 'CoinGecko (USD)', data: data.coingecko_chart.map((p) => ({ x: p[0], y: p[1] })),
        borderColor: '#9ca3af', borderWidth: 1.5, pointRadius: 0, tension: 0.2 });
    }
    (data.markets || []).forEach((m, i) => {
      if (!m.history.length) return;
      sets.push({ label: `${m.exchange} ${m.pair}`, data: m.history.map((p) => ({ x: p[0], y: p[1] })),
        borderColor: colors[i % colors.length], backgroundColor: colors[i % colors.length],
        // points only: candles exist only for days with trades, a line would invent prices in between
        borderWidth: 1.5, pointRadius: 3.5, showLine: false });
    });
    const ref = data.reference && data.reference.price_usdt;
    if (ref && sets.length) {
      const xs = sets.flatMap((s) => s.data.map((p) => p.x));
      sets.push({ label: 'Reference', data: [{ x: Math.min(...xs), y: ref }, { x: Math.max(...xs), y: ref }],
        borderColor: '#6b7280', borderDash: [6, 4], borderWidth: 1, pointRadius: 0 });
    }
    const dark = document.documentElement.classList.contains('dark');
    const tick = dark ? '#d1d5db' : '#4b5563';
    if (chart) chart.destroy();
    chart = new Chart($('bcnm-chart'), {
      type: 'line',
      data: { datasets: sets },
      options: {
        responsive: true, maintainAspectRatio: false, animation: false,
        interaction: { mode: 'nearest', intersect: false },
        scales: {
          x: { type: 'time', time: { unit: 'day' }, ticks: { color: tick } },
          y: { ticks: { color: tick, callback: (v) => price(v) } },
        },
        plugins: {
          legend: { labels: { color: tick } },
          tooltip: { callbacks: { label: (c) => `${c.dataset.label}: ${price(c.parsed.y)}` } },
        },
      },
    });
  }

  async function load(refresh) {
    $('bcnm-updated').textContent = 'Loading…';
    try {
      // POST: BasicSwap allows GET only for its own listed read routes (fail closed)
      const r = await fetch('/json/bcnmarkets' + (refresh ? '/refresh' : ''), {
        method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}',
      });
      data = await r.json();
      if (data.error) throw new Error(data.error);
      render();
    } catch (e) {
      $('bcnm-updated').textContent = 'Market data unavailable: ' + e.message;
    }
  }

  document.addEventListener('DOMContentLoaded', () => {
    if (!$('bcn-market')) return;
    $('bcnm-refresh').addEventListener('click', () => load(true));
    $('bcnm-amount').addEventListener('input', renderAmount);
    load(false);
    setInterval(() => load(false), 5 * 60 * 1000);
  });
})();
