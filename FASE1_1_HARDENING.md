# TankFlow — Fase 1.1 (hardening incremental)

## Alterações aplicadas
- Tokens de sessão passam a usar 32 bytes gerados por `RandomNumberGenerator`, em vez de concatenar GUIDs.
- Limpeza oportunista limitada de sessões expiradas no middleware API para reduzir crescimento do dicionário em memória.
- Nome original de anexos é sanitizado (basename, remoção de caracteres de controle, limite de tamanho); nome armazenado continua aleatório e usa extensão validada.

## Limitações e riscos ainda abertos (não considerar resolvidos)
- **Uploads ainda são servidos pelo caminho estático `/uploads/` em `wwwroot`.** Isso pode expor documentos sem autenticação. A solução definitiva é migrar armazenamento para fora de `wwwroot` e criar endpoint autenticado de download, ajustando o frontend.
- Sessões continuam em memória e não sobrevivem a reinícios; não é apropriado para múltiplas instâncias.
- Restauração ainda não é transação coordenada entre banco e arquivos. Deve ser redesenhada com staging, validação, backup prévio e troca atômica/rollback.
- A matriz de permissões exige testes de endpoint por papel; regras baseadas em prefixos podem deixar lacunas.
- SDK .NET 9 não disponível neste ambiente: build e testes de execução não foram realizados.

## Checklist de validação antes de instalar
1. `dotnet restore`
2. `dotnet build`
3. `dotnet test` (após adicionar testes automatizados)
4. Testar login válido/inválido e rate limit.
5. Testar cada perfil (Admin, Qualidade, Operador, Somente leitura) em operações GET/POST/PUT/PATCH/DELETE.
6. Testar anexos com nomes longos, caracteres de controle, extensões permitidas e rejeitadas, tamanho acima do limite e download direto.
7. Testar restauração com ZIP válido, ZIP malicioso, banco inválido, falha durante restauração e recuperação do backup pré-restauração.
8. Confirmar que arquivos de `wwwroot/uploads` não ficam acessíveis anonimamente — **atualmente esta verificação deve falhar e a migração de armazenamento privado permanece pendente**.

## Próxima melhoria técnica prioritária
Migrar anexos para diretório privado fora do webroot e entregar os arquivos por endpoint autenticado com autorização por perfil e relação com a OP/registro.
