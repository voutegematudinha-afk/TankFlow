# TankFlow — Fase 1.2: Anexos privados (incremental)

## Alterações aplicadas
- Bloqueio de acesso estático direto à rota `/uploads` antes do middleware de arquivos estáticos.
- Listagens de anexos passam a fornecer URLs `/api/attachments/download/{id}` em vez de URLs estáticas.
- Endpoint de download consulta metadados no banco, resolve o nome armazenado e entrega o arquivo com `X-Content-Type-Options: nosniff`.
- Upload restringe os tipos de vínculo a uma allowlist de parent types.
- Mantém o armazenamento físico atual em `wwwroot/uploads` para compatibilidade com rotinas existentes de backup/Data Book, mas não o expõe via static files.

## Atenção / limitações
- Esta é uma mitigação incremental, não uma auditoria completa de autorização por documento. A rota de download exige sessão válida pela camada middleware, porém a autorização de acesso baseada no vínculo específico (OP/registro e perfil) ainda precisa ser implementada e testada.
- O frontend atual pode precisar de adaptação para pré-visualização de anexos, pois iframe/link direto não envia o header de sessão customizado. Verificar e implementar download via fetch autenticado/blob no próximo ciclo.
- Uploads antigos/links hardcoded devem ser migrados para as URLs da API; links `/uploads/...` deixam de funcionar diretamente.
- O build e testes de runtime não foram executados por ausência do SDK .NET 9 neste ambiente.
- A allowlist de parent types deve ser comparada com todos os usos reais da interface; novos tipos legítimos podem precisar ser incluídos.

## Testes recomendados
1. Acesso anônimo a `/uploads/<arquivo>` deve retornar 404.
2. Download `/api/attachments/download/<id>` sem sessão deve retornar 401.
3. Download com sessão válida deve entregar arquivo existente.
4. IDs inexistentes devem retornar 404.
5. Upload com parentType não permitido deve retornar 400.
6. Confirmar preview/ download na interface para PDF e imagens.
7. Testar Data Book ZIP e backup, inclusive recuperação de arquivos.
