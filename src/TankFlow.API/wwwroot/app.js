/**
 * TankFlow — ponto de entrada legado
 *
 * A partir da v0.3 o frontend foi modularizado:
 *   js/config.js  → constantes
 *   js/utils.js   → helpers puros
 *   js/ui.js      → toast, modal, loading, sidebar
 *   js/auth.js    → sessão, login, readonly
 *   js/api.js     → cliente HTTP + auditoria
 *   js/app.main.js → lógica de negócio (OPs, qualidade, soldagem, etc.)
 *
 * O index.html já carrega os módulos na ordem correta.
 * Este arquivo existe apenas para compatibilidade com caches antigos.
 */
console.info('[TankFlow] Frontend modular v0.3 — use os scripts em /js/');
