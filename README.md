# Madcast

Aplicativo nativo de Windows para jogar RPG de mesa online: chat com dados, fichas, status, turnos e som controlado pelo mestre. Feito em C# com .NET 10 e WPF.

É um **projeto de estudo, sem fins comerciais**, em estágio de protótipo.

## Inspiração e créditos

O Madcast é inspirado no [**Firecast**](https://firecast.app/pt_br/), do Grupo RRPG Firecast, um programa brasileiro para jogar RPG de mesa online. Se você procura uma ferramenta completa, use o original.

Este projeto é independente: não tem vínculo com o Grupo RRPG Firecast nem aprovação dele. Não usa código, imagens ou servidores do Firecast e não se conecta às mesas dele. O nome e a marca Firecast pertencem aos seus donos. As funções foram estudadas pelo uso do programa e pela [documentação e API públicas de plugins](https://github.com/rrpgfirecast/firecast).

## O que já funciona

- **Mesa:** o mestre abre a mesa no próprio computador e os jogadores entram por endereço e senha.
- **Papéis:** mestre, jogador e espectador, com voz, silêncio, chat moderado e remoção.
- **Chat:** fala, ação, narração, NPC, mensagem privada, rolagens públicas e secretas, histórico salvo.
- **Biblioteca e fichas:** pastas, personagens e anotações, com dono e visibilidade. Há uma ficha genérica e uma d20 simples, com rolagem direto do campo.
- **Status:** barras e linha de status por jogador.
- **Turnos:** iniciativa, rodadas, efeitos com duração e atores ocultos dos jogadores.
- **Som:** o mestre toca músicas e efeitos (MP3, WAV, M4A) para todos; cada um ajusta o próprio volume.

Ainda não há mapa de combate, conversa por voz, macros, YouTube, lista pública de mesas nem painéis arrastáveis.

## Como rodar

Requer Windows 10 ou 11 e o [SDK do .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet run --project src/Madcast.App
```

Para testar sozinho, abra um segundo jogador, com dados separados, e entre em `127.0.0.1:7777`:

```powershell
dotnet run --project src/Madcast.App --no-build -- --profile jogador
```

Testes:

```powershell
dotnet test
```

## Comandos do chat

| Comando | O que faz |
| --- | --- |
| `/r 2d6+3 texto` | Rola dados. Aceita `d20`, `4d6kh3` (mantém os 3 maiores), `2d20kl1` (mantém o menor), `1d%`, `+ - * /` e parênteses |
| `/rs 1d20` | Rolagem secreta, só você e o mestre veem |
| `/me texto` | Descreve uma ação |
| `/w nick texto` | Mensagem privada. Use aspas se o nick tiver espaço |
| `/barra vida -5` | Altera a sua barra: `+5` soma, `-5` subtrai, `=5` define |
| `/n texto` | Narração (mestre) |
| `/npc "Nome" texto` | Fala como NPC (mestre) |
| `/turno` | Próximo turno (mestre) |
| `/ajuda` | Mostra a lista |

## Jogar com outras pessoas

1. O mestre marca **Aceitar jogadores de outros computadores**, define uma senha e abre a mesa. O Windows pode pedir para liberar o Madcast no firewall.
2. Os jogadores entram com o endereço mostrado no topo da mesa.

Isso funciona direto na mesma rede. Pela internet, use uma VPN como o [Tailscale](https://tailscale.com/) e passe o endereço dela aos jogadores.

> **Atenção:** a conexão ainda é HTTP, sem criptografia. Senha, chat e áudio podem ser lidos por quem controla a rede no caminho; só a identidade do seu computador vai cifrada. Evite abrir a porta do roteador; uma VPN já criptografa o tráfego. Não reutilize senhas importantes.

## Como o código está organizado

| Projeto | Responsabilidade |
| --- | --- |
| `src/Madcast.Core` | Regras sem dependência de tela ou rede: dados, comandos, fichas, combate e contratos |
| `src/Madcast.Server` | Mesa: permissões, SignalR, áudio por HTTP e SQLite |
| `src/Madcast.App` | App WPF (MVVM), reprodução de som e cliente de rede |
| `tests/Madcast.Tests` | Testes de regras, permissões, servidor real, mixagem e view models |

O servidor roda dentro do app do mestre, mas é um projeto separado para poder ser hospedado à parte no futuro. Toda permissão é decidida nele (`RoomService`); o app só esconde botões.

Cada computador tem um segredo que nunca sai dele. A mesa recebe só uma identidade derivada desse segredo e exclusiva dela, para o dono de uma mesa não conseguir se passar por você em outra. Tentativas de senha são limitadas por endereço.

Rolar pela ficha de um personagem escondido não revela o nome dele: se for o mestre, só ele e o dono da ficha veem a rolagem; se for um jogador, todos veem, mas sem o nome.

Para criar outro sistema de ficha, adicione um `SheetTemplate` em `src/Madcast.Core/Sheets/SheetTemplate.cs`. A tela é montada a partir dele.

Os dados ficam em `%APPDATA%\Madcast`.

## Licença

[MIT](LICENSE). A licença cobre apenas o código deste repositório.
