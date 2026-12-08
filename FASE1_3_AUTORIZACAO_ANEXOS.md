# Fase 1.3 — Autorização de leitura de anexos e preview

## Alterações
- Listagem de anexos (`GET /api/attachments/{parentType}/{parentId}`) agora aplica allowlist de tipos por perfil.
- Download (`GET /api/attachments/download/{id}`) recupera ParentType no registro e aplica a mesma política.
- Preview de PDF/imagens no frontend busca o arquivo com o header `X-TankFlow-Session` e usa Blob URL para exibição, em vez de navegar diretamente para o endpoint privado.

<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:44453bd0156979cc187a5a756ecbe9b4238316aa1bf6452ffb90d3060773d33b -->

## Política da primeira versão (registro histórico; não é a matriz vigente)

<!-- /coderabbit-ai-generated:v1 -->
- Admin e Somente leitura: leitura liberada para todos os ParentType.
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:c15f4e24330a1bcfec28faa498df535b466d4bbf5161df97464c69b368fbcad2 -->

- Qualidade: inspection/inspections, databook/databook-docs, lp-report, order-welder, welders.

<!-- /coderabbit-ai-generated:v1 -->
- Operador: material, order-welder, lp-report, production-order(s), welder(s).
- Outros perfis/tipos: bloqueados.

## Limitações / validação necessária
- A política é baseada no ParentType e perfil, ainda não valida autorização de cada documento por OP/objeto (ownership / vínculo específico). Allowlist precisa ser confirmada com os usos reais dos módulos antes de produção.
- O preview cria Blob URLs. Uma revisão do ciclo de vida/revogação desses URLs e testes de browser é recomendada.
- Build e testes runtime não foram executados neste ambiente por ausência de SDK .NET 9.
- Testar cada perfil com anexos legítimos e tentativa de acesso cruzado, bem como Data Book, LP, materiais, inspeção, calibração/manutenção e backups.
