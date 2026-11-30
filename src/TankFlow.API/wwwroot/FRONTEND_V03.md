# TankFlow Frontend v0.3 — Melhoria estrutural

## O que mudou (item 1 da tabela: Frontend)

Antes:
- Um único `app.js` com ~170 funções e linhas de até 5000 caracteres
- Difícil de manter, testar e evoluir

Agora:
```
wwwroot/
├── index.html          (carrega módulos na ordem certa)
├── app.js              (compatibilidade / aviso)
├── styles.css
├── js/
│   ├── config.js       → constantes e versão
│   ├── utils.js        → helpers puros (datas, badges, emptyState…)
│   ├── ui.js           → toast, modais, loading, sidebar
│   ├── auth.js         → sessão, login, logout, modo leitura
│   ├── api.js          → fetch wrapper + auditoria
│   ├── app.main.js     → lógica de negócio (OPs, qualidade, etc.)
│   └── app.legacy.js   → backup do arquivo original
```

## Benefícios
- Separação clara de responsabilidades
- Código de autenticação e API legível e documentado
- Base pronta para evoluir Dashboard, UI e novos módulos sem bagunça
- 100% compatível com a API e o comportamento atual

## Como usar
1. Substitua a pasta `wwwroot` (ou apenas `index.html` + pasta `js/`)
2. Rode a API normalmente (`dotnet run`)
3. Abra o site — deve funcionar exatamente como antes, com a estrutura nova por baixo

## Próximo item da tabela
**UI/UX** — redesign visual (cores, espaçamentos, tabelas, cards, responsividade)
