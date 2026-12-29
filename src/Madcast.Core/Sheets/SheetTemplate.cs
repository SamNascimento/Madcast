namespace Madcast.Core.Sheets;

public enum SheetFieldKind { Text, Number, LongText }

/// <param name="RollFormula">
/// Rolagem disparada pelo campo. <c>{chave}</c> vira o valor do campo e <c>{chave:mod}</c>,
/// o modificador do atributo.
/// </param>
/// <param name="ShowsModifier">Exibe o modificador calculado a partir do valor.</param>
public sealed record SheetField(
    string Key, string Label, SheetFieldKind Kind = SheetFieldKind.Text,
    string? RollFormula = null, bool ShowsModifier = false);

public sealed record SheetSection(string Title, IReadOnlyList<SheetField> Fields);

/// <summary>
/// Descreve uma ficha como dados. Um sistema novo entra aqui sem precisar de tela própria.
/// </summary>
public sealed record SheetTemplate(string Id, string Name, IReadOnlyList<SheetSection> Sections)
{
    public SheetField? FindField(string key) =>
        Sections.SelectMany(s => s.Fields).FirstOrDefault(f => f.Key == key);
}

public static class SheetTemplates
{
    public const string NoteId = "note";

    public static SheetTemplate Generic { get; } = new("generic", "Genérica",
    [
        new("Identidade",
        [
            new("concept", "Conceito"), new("origin", "Origem"), new("level", "Nível", SheetFieldKind.Number),
        ]),
        new("Testes rápidos",
        [
            new("roll1.name", "Teste 1"), new("roll1", "Rolagem 1", RollFormula: "{roll1}"),
            new("roll2.name", "Teste 2"), new("roll2", "Rolagem 2", RollFormula: "{roll2}"),
            new("roll3.name", "Teste 3"), new("roll3", "Rolagem 3", RollFormula: "{roll3}"),
        ]),
        new("Características", [new("traits", "Características e poderes", SheetFieldKind.LongText)]),
        new("Inventário", [new("inventory", "Itens", SheetFieldKind.LongText)]),
        new("Anotações", [new("notes", "História e anotações", SheetFieldKind.LongText)]),
    ]);

    public static SheetTemplate D20 { get; } = new("d20", "d20 simples",
    [
        new("Identidade",
        [
            new("class", "Classe"), new("level", "Nível", SheetFieldKind.Number),
            new("ancestry", "Raça"), new("background", "Antecedente"),
        ]),
        new("Atributos",
        [
            Attribute("str", "Força"), Attribute("dex", "Destreza"), Attribute("con", "Constituição"),
            Attribute("int", "Inteligência"), Attribute("wis", "Sabedoria"), Attribute("cha", "Carisma"),
        ]),
        new("Combate",
        [
            new("ac", "Classe de armadura", SheetFieldKind.Number),
            new("speed", "Deslocamento"),
            new("initiative", "Bônus de iniciativa", SheetFieldKind.Number, "1d20+{initiative}"),
            new("proficiency", "Proficiência", SheetFieldKind.Number),
        ]),
        new("Ataques",
        [
            new("atk1.name", "Ataque 1"),
            new("atk1.bonus", "Acerto 1", SheetFieldKind.Number, "1d20+{atk1.bonus}"),
            new("atk1.damage", "Dano 1", RollFormula: "{atk1.damage}"),
            new("atk2.name", "Ataque 2"),
            new("atk2.bonus", "Acerto 2", SheetFieldKind.Number, "1d20+{atk2.bonus}"),
            new("atk2.damage", "Dano 2", RollFormula: "{atk2.damage}"),
        ]),
        new("Perícias e magias", [new("skills", "Perícias, talentos e magias", SheetFieldKind.LongText)]),
        new("Inventário", [new("inventory", "Itens", SheetFieldKind.LongText)]),
        new("Anotações", [new("notes", "História e anotações", SheetFieldKind.LongText)]),
    ]);

    public static SheetTemplate Note { get; } = new(NoteId, "Anotação",
        [new("Texto", [new("text", "Conteúdo", SheetFieldKind.LongText)])]);

    public static IReadOnlyList<SheetTemplate> ForCharacters { get; } = [Generic, D20];

    public static SheetTemplate? Find(string? id) =>
        id == NoteId ? Note : ForCharacters.FirstOrDefault(t => t.Id == id);

    private static SheetField Attribute(string key, string label) =>
        new(key, label, SheetFieldKind.Number, $"1d20+{{{key}:mod}}", ShowsModifier: true);
}
