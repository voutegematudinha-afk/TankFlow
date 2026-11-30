<!-- coderabbit-ai-generated:v1 -->

# TankFlow para Windows

## Instalar e abrir

1. Use Windows x64. Instale o **.NET Desktop Runtime 10** e o **ASP.NET Core Runtime 10**, ambos x64, na [página do .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0). O SDK não é necessário.
2. Se o Windows não tiver o [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/#download-section), instale a versão Evergreen.
3. Execute `TankFlow-Setup-x64.exe` e abra **TankFlow** pelo atalho. O instalador é para o usuário atual. O pacote não tem assinatura digital. Na versão portátil, extraia todo o ZIP e abra `TankFlow.exe` na pasta extraída.
4. No primeiro uso local, crie uma senha para a conta `admin`. Use a conta e a senha recém-criada para entrar.

## Trazer dados de uma instalação existente

1. Na versão antiga, clique em **Backup** para baixar o ZIP completo.
2. Na versão Windows, entre como administrador e abra **Backups / Restaurar** para restaurar o ZIP. Faça isso antes de cadastrar novas OPs na versão Windows: restaurar substitui o banco ativo.
3. Confira as OPs e os anexos. As contas e as preferências armazenadas no navegador antigo não fazem parte do ZIP de backup; recrie as contas necessárias no menu de administração.

Banco, contas, anexos e backups da edição Windows ficam em `%LOCALAPPDATA%\TankFlow\Data`. A pasta é preservada em atualizações e na desinstalação. Guarde uma cópia do backup fora desse computador.

## Usar as mesmas OPs em dois computadores

Os dois computadores devem acessar **uma única instalação do TankFlow**. Depois que o servidor central estiver configurado com HTTPS, abra o endereço pelo navegador ou inicie o executável pelo atalho com `--server https://servidor`. Use um endereço de servidor confiável, na raiz do site e com certificado válido. O modo servidor usa as contas e os dados da instalação central. Abrir dois executáveis no modo local cria duas instalações independentes.

<!-- coderabbit-ai-generated:v1 -->

<!-- coderabbit-ai-generated-section:v1:40eb9000cfbc8c2fae48948bc945dff41eeeaa9bae4c4fe9a916e8cefd867834 -->

## Atualização e diagnóstico

Feche o TankFlow antes de executar o instalador e use o atalho existente para reabrir. Na primeira abertura local de uma nova versão, o aplicativo cria uma cópia do SQLite e dos anexos antes de inicializar o banco da nova versão. A tela **Diagnóstico** mostra a versão da interface e da API, a última atualização local e o último backup legível para o administrador. O backup antes de atualizar não substitui uma cópia guardada fora do computador.

O backup automático roda enquanto o TankFlow local estiver aberto. Para definir um horário ou uma segunda pasta, um administrador pode acrescentar o objeto `Backup` ao arquivo `%LOCALAPPDATA%\TankFlow\Data\appsettings.json`, preservando as configurações de conta existentes. Exemplo:

```json
{
  "Backup": {
    "DailyAt": "16:30",
    "Retention": 30,
    "MirrorFolder": "E:\\TankFlowBackups"
  }
}
```

`DailyAt` é o horário local a partir do qual a cópia do dia pode começar. O aplicativo verifica a cada 15 minutos e também ao abrir. `MirrorFolder` é opcional e deve ser uma pasta com caminho absoluto, de preferência em outro disco. Se ela estiver indisponível, o backup local permanece salvo e a falha aparece no Diagnóstico. A retenção automática vale para a pasta local.

## Gerar novamente os pacotes

<!-- /coderabbit-ai-generated:v1 -->

Na raiz do código-fonte, com SDK .NET 10, Python 3 e NSIS (`makensis`) disponíveis no PATH:

```text
python packaging/windows/build.py caminho-de-saida
```

O processo gera o instalador e a versão portátil para Windows x64.