using System.Xml.Linq;

#nullable enable annotations

namespace EQLogParser;

[TestClass]
public sealed class FightTableInputMarkupTest
{
  [TestMethod]
  public void RightPressIsRememberedBeforeTheContextMenuOpens()
  {
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EQLogParser.sln"))) dir = dir.Parent;
    var path = Path.Combine(dir?.FullName ?? "", "EQLogParser", "src", "ui", "common", "FightTable.xaml");
    if (!File.Exists(path)) Assert.Inconclusive($"FightTable.xaml was not found at {path}.");

    var xaml = XDocument.Load(path);
    XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
    var grid = xaml.Descendants().Single(element => (string?)element.Attribute(x + "Name") == "fightGrid");
    Assert.AreEqual("GridPreviewRightButtonDown", (string?)grid.Attribute("PreviewMouseRightButtonDown"));
    Assert.AreEqual("GridContextMenuOpening", (string?)grid.Attribute("ContextMenuOpening"));
  }
}
