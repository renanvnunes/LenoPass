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
