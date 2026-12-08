/**
 * TankFlow — Configuração global
 * Centraliza constantes e chaves usadas em todo o frontend.
 */
(function (global) {
  'use strict';

  const TankFlowConfig = {
    API: window.location.origin,
    AUTH_KEY: 'tankflow_session_v1',
    DB_TEMPLATES_KEY: 'tankflow_db_templates_v1',
    TOAST_DURATION_MS: 3500,
    VALIDITY_WARNING_DAYS: 7,
    VERSION: document.querySelector('meta[name="application-version"]')?.content,
  };

  // Compatibilidade com código legado
  global.API = TankFlowConfig.API;
  global.TF_AUTH_KEY = TankFlowConfig.AUTH_KEY;
  global.TF_DB_TEMPLATES_KEY = TankFlowConfig.DB_TEMPLATES_KEY;
  global.TankFlowConfig = TankFlowConfig;
})(window);
