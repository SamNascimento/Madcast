# Madcast

Aplicativo Windows para RPG de mesa online, em C# com .NET 10 e WPF. Projeto de estudo, sem fins comerciais, inspirado no Firecast.

## Comandos

```powershell
dotnet build
dotnet test
dotnet run --project src/Madcast.App
dotnet run --project src/Madcast.App --no-build -- --profile jogador
```

`--profile` separa os dados, para abrir mestre e jogador no mesmo computador.

## Arquitetura

- `src/Madcast.Core`: regras e contratos, sem tela nem rede.
- `src/Madcast.Server`: mesa com SignalR, áudio por HTTPS e SQLite. Roda dentro do app do mestre.
- `src/Madcast.App`: WPF com MVVM, som e cliente de rede.
- `tests/Madcast.Tests`: xUnit.

## Regras do projeto

- Permissão e visibilidade são decididas no servidor (`RoomService`). O app só esconde botões.
- Dados vindos da rede não são confiáveis: valide tamanho, formato e nome de arquivo.
- Toda conexão passa por `RoomTrust`, que confere a chave da mesa. Não crie `HttpClient` ou `HubConnection` sem ele.
- O que um jogador não pode ver não sai do servidor.
- Fichas são dados (`SheetTemplate`), sem tela própria por sistema.
- Correção de bug vem com teste.
- Avisos de compilação são erros.

## Código

- Comentários e XML doc em português brasileiro, explicando o porquê.
- Nomes, logs e códigos de erro em inglês. Textos da interface em português.

## Firecast

Não use código, imagens ou servidores do Firecast, nem descompile o programa. Mantenha os créditos no README e na tela "Sobre".
