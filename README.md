# LenoPass

Gerenciador de senhas próprio: app desktop (Linux e Windows) e Android, sincronizando com uma API.

Feito com [Avalonia](https://avaloniaui.net/) e .NET 10.

## Como funciona

- A senha mestra passa pelo Argon2id e gera duas chaves: uma de **login**, enviada ao servidor, e uma de **criptografia**, que nunca sai do aparelho.
- O cofre é cifrado com AES-256-GCM no aparelho. O servidor só guarda o arquivo cifrado e não consegue ler as senhas.
- **2FA opcional:** o primeiro login num aparelho pede o código do app autenticador. Os logins seguintes nesse aparelho não pedem. Ao ativar, o app mostra 8 códigos de recuperação para o caso de perder o celular.
- **Aparelhos:** a página Segurança lista onde a conta está conectada e permite remover um aparelho. Trocar a senha mestra recifra o cofre e desconecta os outros aparelhos.

## Estrutura

```
src/LenoPass.Shared/    criptografia, TOTP e contrato da API (sem UI)
src/LenoPass.Core/      telas e serviços compartilhados (desktop + Android)
src/LenoPass/           app desktop
src/LenoPass.Android/   APK (instalado direto, sem Play Store)
src/LenoPass.Server/    API da VPS (SQLite)
extension/              extensão do navegador (Chrome, Edge, Brave)
tests/LenoPass.Tests/   testes da criptografia e do TOTP
```

## Instalação

Baixe o `.deb` (Linux) ou o instalador `.exe` (Windows) na página de [Releases](https://github.com/renanvnunes/LenoPass/releases). Os dois são compilados com Native AOT.

Para gerar localmente:

```bash
packaging/build-deb.sh                                              # Linux → dist/lenopass_<versão>_amd64.deb
powershell -ExecutionPolicy Bypass -File packaging/build-windows.ps1 -Installer   # Windows → dist/LenoPass_<versão>_win-x64-setup.exe
```

**Atualização automática:** o app instalado busca uma versão nova uma vez por dia e mostra uma faixa com o botão **Atualizar**. No Windows ele baixa o instalador, fecha e abre sozinho. No Linux baixa o `.deb` e pede a senha do sistema para instalar. Antes de instalar, o arquivo é conferido contra o `SHA256SUMS` do release. A busca automática pode ser desligada em Segurança → Aplicativo.

**Novo release:** aumente a `<Version>` em `src/LenoPass/LenoPass.csproj` e faça push (ou merge) na `main`. O GitHub Actions compila os dois pacotes e publica o release `v<versão>` sozinho. Push sem mudar a versão só compila.

## Extensão do navegador

Preenche logins no Chrome, Edge e Brave usando o app desktop: a extensão não guarda nem cifra nada, pede cada login ao app na hora (native messaging). Precisa do LenoPass desktop aberto e desbloqueado.

1. Abra o LenoPass desktop uma vez: ele se registra nos navegadores instalados.
2. Baixe o `lenopass-extension-<versão>.zip` do release e descompacte numa pasta fixa (ou use a pasta `extension/` deste repositório).
3. No navegador, abra `chrome://extensions`, ligue o **Modo do desenvolvedor**, clique em **Carregar sem compactação** e escolha a pasta.
4. Clique no ícone do LenoPass (ou `Ctrl+Shift+L`) → **Conectar** e confirme no app se o código for o mesmo.

No dia a dia: ao focar o campo de login, a lista do LenoPass aparece embaixo dele; depois de entrar num site com uma senha nova ou trocada, a extensão pergunta se quer salvar/atualizar no cofre. Para não ter dois avisos, desligue o gerenciador do navegador em `chrome://password-manager/settings` (**Oferecer para salvar senhas** e **Login automático**).

Segurança: só a extensão do LenoPass (ID fixo `lgkpjgjlgbjikcgoiakknbpljhnllpnf`) pode abrir o host; cada navegador precisa ser pareado no app, que guarda só o hash da chave (Segurança → Extensão do navegador → Desconectar todas). A extensão só age na aba quando você abre o popup ou usa o atalho, e só preenche logins do mesmo site (`github.com.golpe.io` não recebe o login do `github.com`); de outros sites dá só para copiar.

## Desenvolvimento

Requer o SDK do .NET 10.

```bash
# Servidor local (a pasta data/ guarda o banco)
LENOPASS_AllowRegister=true ASPNETCORE_URLS=http://127.0.0.1:5080 \
  dotnet run --project src/LenoPass.Server

# App desktop (servidor: http://127.0.0.1:5080)
dotnet run --project src/LenoPass

# Testes
dotnet test
```

## Servidor na VPS

### Easypanel (Docker)

1. Crie um serviço **App** apontando para este repositório, com build por **Dockerfile** (o da raiz).
2. Em **Volumes/Mounts**, monte um volume em `/data`: é onde fica o banco.
3. Em **Domains**, configure o domínio com a porta interna `8080`. O Easypanel cuida do HTTPS.
4. No primeiro deploy, defina `LENOPASS_AllowRegister=true`, crie sua conta pelo app e depois remova a variável.

### Sem Docker

```bash
dotnet publish src/LenoPass.Server -c Release -r linux-x64 -o publish
```

Copie `publish/LenoPass.Server` e `libe_sqlite3.so` para a VPS e rode como serviço systemd com estas variáveis:

| Variável | Uso |
|---|---|
| `ASPNETCORE_URLS=http://127.0.0.1:5080` | Escuta só local. O HTTPS fica no Caddy ou nginx na frente. |
| `LENOPASS_DataDir=/var/lib/lenopass` | Pasta do banco. É ela que precisa de backup. |
| `LENOPASS_AllowRegister=true` | Libera a criação de contas. Desligue depois de criar a sua. |
| `LENOPASS_AuthRateLimit=10` | Tentativas de login por minuto e por IP (padrão: 10). |
| `LENOPASS_TrustProxy=true` | Aceita o IP do cliente vindo de qualquer proxy. Já vem ligado no Dockerfile. |

O app só aceita servidores com HTTPS (exceto `localhost`).

## Licença

[MIT](LICENSE) © 2026 Renan Nunes
