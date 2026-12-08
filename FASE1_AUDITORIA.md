# TankFlow — Fase 1: Estabilização e auditoria inicial

## Escopo realizado
- Inspeção do código-fonte, configuração, endpoints de autenticação/permissão, anexos e backup/restauração.
- Remoção do README da senha temporária explícita; texto substituído por orientação segura.
- Registro de riscos e checklist de validação para ambiente com SDK .NET 9.

## Achados que exigem atenção

### Alta prioridade — validar antes de implantação
1. **Credencial de recuperação:** havia senha temporária em texto no README. Removida nesta cópia. Se essa credencial ainda estiver válida, troque-a imediatamente.
2. **Arquivos de anexos:** uploads são servidos pela pasta pública `wwwroot/uploads`; confirme se arquivos sensíveis (certificados, documentos de soldadores, relatórios) devem exigir autorização e se não há execução de conteúdo ativo.
3. **Restauração:** a rotina substitui o banco e depois restaura anexos; uma falha no meio pode deixar a restauração parcial. Recomenda-se fluxo transacional/temporário com validação e troca coordenada, além de teste real de recuperação.
4. **Sessões em memória:** tokens e limitação de login estão armazenados em memória. Reinício invalida sessões; em múltiplas instâncias, sessões e bloqueio de login não são compartilhados.

### Média prioridade
5. **Política de autorização:** revisar endpoint por endpoint e método HTTP; a política atual é baseada em caminhos e regras centralizadas, portanto novos endpoints precisam ser explicitamente incluídos/revisados.
6. **Antiforgery/CSRF:** endpoint de restauração desabilita antiforgery. Como a autenticação usa header customizado, verificar o front-end e CORS; adicionar controles explícitos para deployment externo.
7. **Erros na restauração:** exceções retornam detalhes da mensagem. Considerar resposta genérica para o cliente e logs internos com correlação.
8. **Configuração:** verificar se o arquivo de configuração e hashes de senha são protegidos no ambiente operacional e se arquivos de backup não ficam expostos pela web.

## Verificação executável pendente
O ambiente de trabalho não possui o SDK .NET (`dotnet` não está disponível), então não foi possível compilar, executar testes automatizados, nem validar a aplicação em runtime. Não declare build/teste aprovado até executar abaixo.

## Checklist de teste (ambiente .NET 9)
- [ ] `dotnet restore TankFlow.sln`
- [ ] `dotnet build TankFlow.sln --configuration Release`
- [ ] `dotnet test TankFlow.sln --configuration Release` (se houver projetos de teste)
- [ ] Login com usuário válido/inválido; bloqueio após tentativas e reset de janela
- [ ] Teste de acesso sem sessão e sessão expirada
- [ ] Verificar matriz Admin / Qualidade / Operador / Leitura em todos os endpoints e operações DELETE
- [ ] Upload de arquivo permitido, extensão inválida, tamanho excessivo, nome malicioso e acesso direto ao URL
- [ ] Backup, download e restauração de ZIP e DB em ambiente de teste
- [ ] Interromper teste de restauração em diferentes etapas e verificar consistência/recuperação
- [ ] Confirmar backup pré-restauração e log de auditoria
<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:b23bd31e133ec7ae953794280b3672d1c0b9db1fe2464381eac816abffad59d0 -->

- [ ] Verificar Data Books históricos, HOLD/liberação, OP e anexos após restauração.

<!-- /coderabbit-ai-generated:v1 -->

## Próxima etapa sugerida
Corrigir/mitigar os pontos 2–4 (anexos, restauração, sessão/limitação), e estabelecer testes automatizados para a matriz de permissões e fluxos críticos.
