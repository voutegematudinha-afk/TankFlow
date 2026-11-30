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

## Gerar novamente os pacotes

Na raiz do código-fonte, com SDK .NET 10, Python 3 e NSIS (`makensis`) disponíveis no PATH:

```text
python packaging/windows/build.py caminho-de-saida
```

O processo gera o instalador e a versão portátil para Windows x64.