<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:0f20ef18b2f1caa142b0a749b66a0e8269d07de0c3a355306cde3dbd67c41fa1 -->

Registro histórico da versão 5.5 — Central NCR descontinuada. As instruções abaixo descrevem aquela versão.

<!-- /coderabbit-ai-generated:v1 -->

Alterações:
- Normalização de aliases de perfil de qualidade (QA/QC/QMS/Quality Assurance/Quality Control) no backend e na autorização client-side.
- Mensagens de erro da API agora preservam status HTTP e extraem message de respostas JSON, facilitando diagnóstico.
- Na NCR em investigação, a UI não tenta iniciar novamente a investigação; deixa editar/salvar a análise.
- Disposição desativada para NCR encerrada/cancelada; botão investigação/causa raiz só aparece nos estados apropriados.

Validação executada: node --check app.main.js e app.js (api.js) sem erro e ZIP testado.
Não foi possível executar compilação .NET ou teste real com sessão/banco/navegador neste ambiente.
Antes de instalar, faça backup da aplicação e do banco.
