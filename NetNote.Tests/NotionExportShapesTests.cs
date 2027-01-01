using System.IO.Compression;
using NetNote.Core.Enums;
using NetNote.Core.Formatting;
using NetNote.Core.Import;
using NetNote.Core.Models;

namespace NetNote.Tests;

/// <summary>
/// Notion exports as they really come (Portuguese workspace, "ExportBlock-" zips): a bare database, a single page,
/// a page with databases in it; and the small pieces that make them read well.
/// </summary>
public class NotionExportShapesTests
{
    private const string IdPage = "30ba240a28b58179b347ef93186cd49f";
    private const string IdSubjects = "30ba240a28b58133ae40c44e6b6936df";
    private const string IdTasks = "30ba240a28b58100b92bd4d438f3b497";
    private const string IdRow = "30ba240a28b581d79c1ac0fbf0425933";
    private const string IdUnknown = "30ba240a28b5812893f0ee95f8201c85";

    // Writes files (CSV with the byte-order mark Notion adds) and zips them as "<name>.zip"
    private static string Zip(TestDatabase db, string name, Dictionary<string, string> files)
    {
        var folder = db.TempFile("src-" + Guid.NewGuid().ToString("N"));
        foreach (var (path, text) in files)
        {
            var full = Path.Combine(folder, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, path.EndsWith(".csv") ? "﻿" + text : text);
        }

        var zip = db.TempFile(name + ".zip");
        ZipFile.CreateFromDirectory(folder, zip);
        return zip;
    }

    private static async Task<Block[]> BlocksInOrderAsync(TestDatabase db, Page page) =>
        (await db.Blocks.GetByPageAsync(page.Id)).OrderBy(b => b.SortKey, StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task ABareDatabase_IsOneTopLevelPage_WithItsRowsTidied()
    {
        await using var db = await TestDatabase.CreateAsync();
        var zip = Zip(db, "ExportBlock-9649beef-7dc7-4830-b6d7-82a255764432", new()
        {
            [$"Anotações da aula {IdPage}.csv"] = "Name,Criada em,Matéria\n",
            [$"Anotações da aula {IdPage}_all.csv"] =
                "Name,Criada em,Matéria\n\"Tecnologia: Aula 5 \",18 de fevereiro de 2026 15:41,Informática\nCálculo: Aula 3,18 de fevereiro de 2026 15:41,Matemática\n"
        });

        var page = await db.Import.ImportNotionZipAsync(zip);

        // No "ExportBlock-…" page around it
        Assert.Equal("Anotações da aula", page.Title);
        Assert.Null(page.ParentId);
        Assert.Equal(["Anotações da aula"], (await db.Pages.GetChildrenAsync(null)).Select(p => p.Title));
        var table = Assert.Single(await db.Blocks.GetByPageAsync(page.Id));
        Assert.Equal(
            [["Name", "Criada em", "Matéria"], ["Tecnologia: Aula 5", "2026-02-18 15:41", "Informática"], ["Cálculo: Aula 3", "2026-02-18 15:41", "Matemática"]],
            table.Props.Rows);
    }

    [Fact]
    public async Task ASinglePage_IsThatPage_NestedToDosAndHeadingsKept()
    {
        await using var db = await TestDatabase.CreateAsync();
        var zip = Zip(db, "ExportBlock-0be5ec59-6b11-4b1e-95cc-bbfca7d2114b", new()
        {
            [$"Bem-vindo ao Notion! {IdPage}.md"] = """
                # Bem-vindo ao Notion!

                - [x]  Crie uma conta
                - [ ]  Clique e **digite `/`**
                    - [ ]  Digite `/página`
                - Um bloco com filhos
                    - Filho

                ## Seção

                ### Subseção

                Texto
                """
        });

        var page = await db.Import.ImportNotionZipAsync(zip);

        Assert.Equal("Bem-vindo ao Notion!", page.Title);
        Assert.Null(page.ParentId);
        var blocks = await BlocksInOrderAsync(db, page);
        Assert.Equal(["Crie uma conta", "Clique e **digite `/`**", "Um bloco com filhos", "Seção", "Subseção", "Texto"],
            blocks.Where(b => b.ParentBlockId is null).Select(b => b.Content));
        var nested = blocks.Single(b => b.Content == "Digite `/página`");
        Assert.Equal(blocks.Single(b => b.Content.StartsWith("Clique")).Id, nested.ParentBlockId);
        Assert.Equal(BlockType.Todo, nested.Type);

        // Notion's "##" and "###" are heading 2 and 3 as they are (NetNote's own export is the one that writes them a level down)
        Assert.Equal([2, 3], blocks.Where(b => b.Type == BlockType.Heading).Select(b => b.Props.Level));
    }

    [Fact]
    public async Task DatabasesLinkedOnALineOfTheirOwn_AreShownInThePage()
    {
        await using var db = await TestDatabase.CreateAsync();
        var zip = Zip(db, "ExportBlock-f925f300-fccf-4fb3-bdaa-0d1b50c9767f", new()
        {
            [$"Planejamento {IdPage}.md"] = $"""
                # Planejamento

                Este é seu acompanhamento.

                [Matérias](Mat%C3%A9rias%20{IdSubjects}.csv)

                Suas avaliações:

                [Avaliações](Avalia%C3%A7%C3%B5es%20{IdTasks}.csv)

                ## Extracurriculares

                [Meu blog](https://app.notion.com/p/{IdUnknown}?pvs=21)
                """,
            [$"Matérias {IdSubjects}.csv"] = "Course Name,Código\nQuímica,QUIM 105\n",
            [$"Matérias {IdSubjects}_all.csv"] =
                $"Course Name,Avaliações,Código\nQuímica,\"Prova final (https://app.notion.com/p/Prova-{IdRow}?pvs=21), Quiz (https://app.notion.com/p/Quiz-{IdUnknown}?pvs=21)\",QUIM 105\n",
            [$"Avaliações {IdTasks}.csv"] = "Concluído,Avaliação\nNo,Prova\n",
            [$"Avaliações {IdTasks}_all.csv"] = "Avaliação,Concluído,Prazo\nProva final,No,20 de maio de 2024\nQuiz 1,Yes,\"February 7, 2024\"\n"
        });

        var page = await db.Import.ImportNotionZipAsync(zip);

        // One page; the databases are in it, not pages of their own
        Assert.Equal("Planejamento", page.Title);
        Assert.Equal(["Planejamento"], (await db.Pages.GetChildrenAsync(null)).Select(p => p.Title));
        Assert.Empty(await db.Pages.GetChildrenAsync(page.Id));

        var blocks = await BlocksInOrderAsync(db, page);
        Assert.Equal(
            ["Paragraph", "Heading3:Matérias", "Table", "Paragraph", "Heading3:Avaliações", "Table", "Heading2:Extracurriculares", "Paragraph"],
            blocks.Select(b => b.Type is BlockType.Heading ? $"Heading{b.Props.Level}:{b.Content}" : b.Type.ToString()));

        // Relations are the names (no raw addresses); dates are ISO; checkboxes TRUE/FALSE
        var tables = blocks.Where(b => b.Type == BlockType.Table).Select(b => b.Props.Rows!).ToArray();
        Assert.Equal([["Course Name", "Avaliações", "Código"], ["Química", "Prova final, Quiz", "QUIM 105"]], tables[0]);
        Assert.Equal([["Avaliação", "Concluído", "Prazo"], ["Prova final", "FALSE", "2024-05-20"], ["Quiz 1", "TRUE", "2024-02-07"]], tables[1]);

        // A link to a Notion page that wasn't exported stays a link to Notion, without the tracking suffix
        Assert.Equal($"[Meu blog](https://app.notion.com/p/{IdUnknown})", blocks[^1].Content);
    }

    [Fact]
    public async Task ADatabaseWithRowPages_StaysAPage_RelationsLinkToImportedPages()
    {
        await using var db = await TestDatabase.CreateAsync();
        var zip = Zip(db, "ExportBlock-11111111-2222-3333-4444-555555555555", new()
        {
            [$"Home {IdPage}.md"] = $"# Home\n\n[Tasks](Tasks%20{IdTasks}.csv)\n\n[Subjects](Subjects%20{IdSubjects}.csv)\n",
            [$"Tasks {IdTasks}.csv"] = "Name\nQuiz 1\n",
            [$"Tasks {IdTasks}_all.csv"] = "Name,Status\nQuiz 1,Done\nQuiz 2,Open\n",
            [Path.Combine($"Tasks {IdTasks}", $"Quiz 1 {IdRow}.md")] = "# Quiz 1\n\nBring a pen.\n",
            [$"Subjects {IdSubjects}.csv"] = "Name\nMath\n",
            [$"Subjects {IdSubjects}_all.csv"] =
                $"Name,Tasks\nMath,\"Quiz 1 (https://www.notion.so/Quiz-1-{IdRow}?pvs=21), Quiz 2 (https://www.notion.so/Quiz-2-{IdUnknown}?pvs=21)\"\n"
        });

        var root = await db.Import.ImportNotionZipAsync(zip);

        // Two top-level pages (Home, and the database with row pages): they go under one "Notion import" page
        Assert.Equal("Notion import", root.Title);
        var top = await db.Pages.GetChildrenAsync(root.Id);
        Assert.Equal(["Home", "Tasks"], top.Select(p => p.Title));
        var quiz = Assert.Single(await db.Pages.GetChildrenAsync(top[1].Id));

        // The database with row pages stays a page, its titles linked to the rows; Home links to it
        var tasksTable = Assert.Single(await db.Blocks.GetByPageAsync(top[1].Id)).Props.Rows!;
        Assert.Equal(PageLinks.Markdown("Quiz 1", quiz.Id), tasksTable[1][0]);
        Assert.Equal("Quiz 2", tasksTable[2][0]);

        // The other database is shown in Home, with its relation turned into a link to the page that was imported
        var home = await BlocksInOrderAsync(db, top[0]);
        Assert.Contains(home, b => b.Content == $"[Tasks]({PageLinks.UrlFor(top[1].Id)})");
        var subjects = home.Single(b => b.Type == BlockType.Table).Props.Rows!;
        Assert.Equal($"{PageLinks.Markdown("Quiz 1", quiz.Id)}, Quiz 2", subjects[1][1]);
    }

    [Fact]
    public async Task AnExport_WhoseFoldersLackTheNotionId_StillJoinsEachPageToItsSubpages()
    {
        // As a real export came: "Dash <id>.md" next to a folder "Dash", and inside it "Projetos <id>.csv" next to "Projetos/" (rows' pages)
        const string idDash = "32555ce880e780768083cef46d4bc97c", idProjects = "32555ce880e780939115e889d0dbe668";
        const string idHours = "32555ce880e780cbba37d3c253a96262", idMarch = "32555ce880e780d683afd3880f9a076a";
        const string idRowPage = "42155ce880e780d3b344ff4b94051cc0";
        await using var db = await TestDatabase.CreateAsync();
        var zip = Zip(db, "ExportBlock-7a63a97f-e3df-4fc1-a452-976c596fc8fa", new()
        {
            [$"Dash {idDash}.md"] = $"# Dash\n\n[Projetos](Dash/Projetos%20{idProjects}.csv)\n\n[Registo Horas](Dash/Registo%20Horas%20{idHours}.csv)\n",
            [Path.Combine("Dash", $"Projetos {idProjects}.csv")] = "Projeto,Estado\nMundial 2027,Aberto\n",
            [Path.Combine("Dash", $"Projetos {idProjects}_all.csv")] =
                $"Projeto,Estado,Registo Horas\nMundial 2027,Aberto,\"Março (Dash/Registo%20Horas/Mar%C3%A7o%20{idMarch}.md)\"\n",
            [Path.Combine("Dash", "Projetos", $"Mundial 2027 {idRowPage}.md")] = "# Mundial 2027\n\nCliente: FAP\n",
            [Path.Combine("Dash", $"Registo Horas {idHours}.csv")] = "Nome\nMarço\n",
            [Path.Combine("Dash", "Registo Horas", $"Março {idMarch}.md")] = "# Março\n\nHoras\n"
        });

        var dash = await db.Import.ImportNotionZipAsync(zip);

        // One page "Dash" (not a page and a second, folder page beside it), holding the two databases as pages
        Assert.Equal("Dash", dash.Title);
        Assert.Null(dash.ParentId);
        Assert.Equal(["Dash"], (await db.Pages.GetChildrenAsync(null)).Select(p => p.Title));
        var databases = await db.Pages.GetChildrenAsync(dash.Id);
        Assert.Equal(["Projetos", "Registo Horas"], databases.Select(p => p.Title));

        // Each keeps its rows' pages as subpages, and the table's titles link to them
        var mundial = Assert.Single(await db.Pages.GetChildrenAsync(databases[0].Id));
        var march = Assert.Single(await db.Pages.GetChildrenAsync(databases[1].Id));
        Assert.Equal(["Mundial 2027"], [mundial.Title]);
        var projects = Assert.Single(await db.Blocks.GetByPageAsync(databases[0].Id), b => b.Type == BlockType.Table).Props.Rows!;
        Assert.Equal(PageLinks.Markdown("Mundial 2027", mundial.Id), projects[1][0]);

        // The relation column names its target page and links to it, with no file path left in the cell
        Assert.Equal(PageLinks.Markdown("Março", march.Id), projects[1][2]);
        Assert.DoesNotContain(".md", projects[1][2]);

        // And Dash links to both databases
        var links = (await db.Blocks.GetByPageAsync(dash.Id)).Select(b => b.Content).ToList();
        Assert.Contains($"[Projetos]({PageLinks.UrlFor(databases[0].Id)})", links);
        Assert.Contains($"[Registo Horas]({PageLinks.UrlFor(databases[1].Id)})", links);
    }

    [Fact]
    public async Task NotionLinksToImportedPages_BecomePageLinks()
    {
        await using var db = await TestDatabase.CreateAsync();
        var zip = Zip(db, "Export-abc", new()
        {
            [$"Home {IdPage}.md"] = $"# Home\n\nSee [Other](https://www.notion.so/Other-{IdRow}) and [help](https://www.notion.com/help/guides).\n",
            [$"Other {IdRow}.md"] = "# Other\n\nText\n"
        });

        var root = await db.Import.ImportNotionZipAsync(zip);

        var pages = await db.Pages.GetChildrenAsync(root.Id);
        var other = pages.Single(p => p.Title == "Other");
        var home = Assert.Single(await db.Blocks.GetByPageAsync(pages.Single(p => p.Title == "Home").Id));
        Assert.Equal($"See [Other]({PageLinks.UrlFor(other.Id)}) and [help](https://www.notion.com/help/guides).", home.Content);
    }

    [Theory]
    [InlineData("ExportBlock-9649beef-7dc7-4830-b6d7-82a255764432", "Notion import")]
    [InlineData("Export-4f2a", "Notion import")]
    [InlineData("My workspace", "My workspace")]
    public async Task TheWrapperPage_IsNamedAfterTheZip_Unless_NotionMadeTheNameUp(string zipName, string expected)
    {
        await using var db = await TestDatabase.CreateAsync();
        var zip = Zip(db, zipName, new() { [$"One {IdPage}.md"] = "# One\n", [$"Two {IdRow}.md"] = "# Two\n" });

        var root = await db.Import.ImportNotionZipAsync(zip);

        Assert.Equal(expected, root.Title);
        Assert.Equal(["One", "Two"], (await db.Pages.GetChildrenAsync(root.Id)).Select(p => p.Title));
    }

    // ---------- The pieces ----------

    [Theory]
    [InlineData("5 de fevereiro de 2024", "2024-02-05")]
    [InlineData("18 de fevereiro de 2026 15:41", "2026-02-18 15:41")]
    [InlineData("February 5, 2024", "2024-02-05")]
    [InlineData("February 5, 2024 3:41 PM", "2024-02-05 15:41")]
    [InlineData("February 5, 2024 12:05 AM", "2024-02-05 00:05")]
    [InlineData("Feb 5th 2024", "2024-02-05")]
    [InlineData("5 février 2024", "2024-02-05")]
    [InlineData("5. Februar 2024", "2024-02-05")]
    [InlineData("1 marzo 2024", "2024-03-01")]
    [InlineData("12 de março de 2024", "2024-03-12")]
    [InlineData("7 mei 2024", "2024-05-07")]
    [InlineData("2024/02/05", "2024-02-05")]
    [InlineData("5 de fevereiro de 2024 → 10 de fevereiro de 2024", "2024-02-05 → 2024-02-10")]
    public void Dates_BecomeISO(string text, string expected)
    {
        Assert.True(NotionDates.TryConvert(text, out var converted));
        Assert.Equal(expected, converted);
    }

    [Theory]
    [InlineData("Quiz 1")]
    [InlineData("31 de fevereiro de 2024")]    // no such day
    [InlineData("5 de pizza de 2024")]         // not a month
    [InlineData("2024-02-05")]                 // already ISO: nothing to do
    [InlineData("02/05/2024")]                 // day or month first? can't know
    [InlineData("Tecnologia: Aula 5")]
    [InlineData("")]
    public void NotDates_AreLeftAlone(string text) => Assert.False(NotionDates.TryConvert(text, out _));

    [Theory]
    [InlineData($"https://www.notion.so/Quiz-1-{IdRow}?pvs=21", IdRow)]
    [InlineData($"https://app.notion.com/p/{IdRow}", IdRow)]
    [InlineData($"https://www.notion.so/workspace/Title-{IdRow}#section", IdRow)]
    [InlineData("https://www.notion.so/30ba240a-28b5-81d7-9c1a-c0fbf0425933", IdRow)]
    [InlineData("https://www.notion.com/pt-br/help/guides", null)]
    [InlineData("https://example.com/Title-30ba240a28b581d79c1ac0fbf0425933", null)]
    public void NotionLinks_IdOf(string url, string? expected) => Assert.Equal(expected, NotionLinks.IdOf(url));

    [Theory]
    [InlineData("https://app.notion.com/p/abc?pvs=21", "https://app.notion.com/p/abc")]
    [InlineData("https://www.notion.so/abc?x=1&pvs=4", "https://www.notion.so/abc?x=1")]
    [InlineData("https://www.notion.so/abc?pvs=4&x=1", "https://www.notion.so/abc?x=1")]
    [InlineData("https://example.com/?pvs=21x", "https://example.com/?pvs=21x")]
    public void NotionLinks_Tidy(string url, string expected) => Assert.Equal(expected, NotionLinks.Tidy(url));

    [Theory]
    [InlineData("14.850000000000001", "14.85")]
    [InlineData("0.30000000000000004", "0.3")]
    [InlineData("-2.5000000000000004", "-2.5")]
    [InlineData("3.0000000000000004", "3")]
    [InlineData("12.5", null)]            // already short
    [InlineData("0,0", null)]             // a decimal comma is text to us
    [InlineData("1.2345678 metres", null)]
    [InlineData("v1.00000001", null)]
    public void Csv_TidyNumber(string text, string? expected) => Assert.Equal(expected, NotionCsv.TidyNumber(text));

    [Fact]
    public void Csv_Clean_Relations_GivenAsFilePaths_LinkToImportedPages_OrKeepOnlyTheTitle()
    {
        var known = Guid.NewGuid();
        Guid? Find(string id) => id == IdRow ? known : null;

        // As a Notion export writes a "relation" column: names, each followed by the page's file (folders URL-encoded, underscores as they are)
        var rows = NotionCsv.Clean(
        [
            ["Projeto", "Registo Horas"],
            ["A", $"Março (Dash______board/Registo%20Horas/Mar%C3%A7o%20{IdRow}.md), Janeiro (Dash______board/Registo%20Horas/Janeiro%20{IdUnknown}.md)"],
            ["B", $"Only (Pasta/Only {IdRow}.md)"],
            ["C", "A note (see intro.md), with a path-like word"]
        ], Find);

        Assert.Equal($"{PageLinks.Markdown("Março", known)}, Janeiro", rows[1][1]); // the imported page is a link; the other is just its name
        Assert.Equal(PageLinks.Markdown("Only", known), rows[2][1]);
        Assert.Equal("A note (see intro.md), with a path-like word", rows[3][1]); // not a Notion file name: left alone
        Assert.DoesNotContain("%", rows[1][1]);
        Assert.DoesNotContain(".md", rows[1][1]);
    }

    [Theory]
    [InlineData("Dash______board/Registo%20Horas/Mar%C3%A7o%2032555ce880e780d683afd3880f9a076a.md", "32555ce880e780d683afd3880f9a076a")]
    [InlineData("Folder/Name 32555CE880E780D683AFD3880F9A076A.md", "32555ce880e780d683afd3880f9a076a")]
    [InlineData("Folder/no id.md", null)]
    [InlineData("32555ce880e780d683afd3880f9a076a.csv", null)]
    public void NotionLinks_IdOfFile(string path, string? expected) => Assert.Equal(expected, NotionLinks.IdOfFile(path));

    [Fact]
    public void Csv_Clean_TrimsRelationsDatesAndCheckboxes()
    {
        var known = Guid.NewGuid();
        Guid? Find(string id) => id == IdRow ? known : null;

        var rows = NotionCsv.Clean(
        [
            [" Name ", "Done", "Due", "Subject", "Mixed"],
            ["  Quiz  ", "Yes", "7 de fevereiro de 2024", $"Math (https://www.notion.so/Math-{IdRow}?pvs=21)", "Yes"],
            ["Exam", "No", "", $"Art, Music (https://www.notion.so/Art-{IdUnknown}?pvs=21)", "Maybe"],
            ["Empty", "", "", "", ""]
        ], Find);

        Assert.Equal(["Name", "Done", "Due", "Subject", "Mixed"], rows[0]);
        Assert.Equal(["Quiz", "TRUE", "2024-02-07", PageLinks.Markdown("Math", known), "Yes"], rows[1]); // "Mixed" has a Maybe: not a checkbox
        Assert.Equal(["Exam", "FALSE", "", "Art, Music", "Maybe"], rows[2]);
        Assert.Equal(["Empty", "", "", "", ""], rows[3]);
    }
}
