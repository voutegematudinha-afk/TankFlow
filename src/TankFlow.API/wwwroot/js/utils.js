/**
 * TankFlow — Utilitários puros
 * Funções auxiliares sem dependência de DOM de negócio.
 */
(function (global) {
  'use strict';

  function emptyState(title, subtitle) {
    return `<div class="empty-state"><strong>${title || ''}</strong>${subtitle || ''}</div>`;
  }

  function badge(status) {
    return `<span class="badge ${status}">${status}</span>`;
  }

  function datePt(date) {
    if (!date) return '—';
    const raw = String(date);
    const d = new Date(raw.length === 10 ? raw + 'T00:00:00' : raw);
    return Number.isNaN(d.getTime()) ? '—' : d.toLocaleDateString('pt-BR');
  }

  function formatDateTime(value) {
    if (!value) return '—';
    const d = new Date(value);
    return Number.isNaN(d.getTime()) ? '—' : d.toLocaleString('pt-BR');
  }

  function localDateKey(date = new Date()) {
    const y = date.getFullYear();
    const m = String(date.getMonth() + 1).padStart(2, '0');
    const d = String(date.getDate()).padStart(2, '0');
    return `${y}-${m}-${d}`;
  }

  function daysBetweenDateKeys(fromKey, toKey) {
    const a = Date.parse(`${fromKey}T00:00:00Z`);
    const b = Date.parse(`${toKey}T00:00:00Z`);
    return Math.round((b - a) / 86400000);
  }

  function validityAlertStatus(days) {
    if (days < 0) return `Vencido há ${Math.abs(days)} ${Math.abs(days) === 1 ? 'dia' : 'dias'}`;
    if (days === 0) return 'Vence hoje';
    if (days === 1) return 'Vence amanhã';
    return `Próximo do vencimento · faltam ${days} dias`;
  }

  function isNotStarted(o) {
    const today = new Date(new Date().toDateString());
    const start = o.dateStart ? new Date(o.dateStart + 'T00:00:00') : null;
    return !!(start && !Number.isNaN(start.getTime()) && start > today);
  }

  /** Mantém cards de OP expandidos após refresh de lista */
  function captureExpandedOrderCards(host) {
    if (!host) return [];
    return Array.from(host.querySelectorAll('details[open]'))
      .map((d) => d.querySelector('summary')?.textContent?.trim())
      .filter(Boolean);
  }

  function restoreExpandedOrderCards(host, titles) {
    if (!host || !titles?.length) return;
    const wanted = new Set(titles);
    host.querySelectorAll('details').forEach((d) => {
      const title = d.querySelector('summary')?.textContent?.trim();
      if (title && wanted.has(title)) d.open = true;
    });
  }

  // Exporta para escopo global (compatível com código legado)
  Object.assign(global, {
    emptyState,
    badge,
    datePt,
    formatDateTime,
    localDateKey,
    daysBetweenDateKeys,
    validityAlertStatus,
    isNotStarted,
    captureExpandedOrderCards,
    restoreExpandedOrderCards,
  });
})(window);
