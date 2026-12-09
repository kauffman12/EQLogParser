using System.IO;

namespace EQLogParser;

[TestClass]
public sealed class RaidReportFileTest
{
  [TestMethod]
  public void PartialWriteCannotReplaceAnExistingReport()
  {
    var folder = Directory.CreateTempSubdirectory();
    try
    {
      var target = Path.Combine(folder.FullName, "raid.html");
      File.WriteAllText(target, "previous complete report");
      using (var staged = new RaidReportFile(target))
      {
        Assert.ThrowsExactly<IOException>(() => staged.Write(writer =>
        {
          writer.Write("partial report");
          throw new IOException("test failure during rendering");
        }, default));
        Assert.ThrowsExactly<InvalidOperationException>(() => staged.Publish(default));
      }

      Assert.AreEqual("previous complete report", File.ReadAllText(target));
      CollectionAssert.AreEqual(new[] { target }, Directory.GetFiles(folder.FullName));
    }
    finally
    {
      folder.Delete(recursive: true);
    }
  }

  [TestMethod]
  public void CancellationBeforePublishKeepsTheOldReportAndRemovesTheStagedFile()
  {
    var folder = Directory.CreateTempSubdirectory();
    try
    {
      var target = Path.Combine(folder.FullName, "raid.html");
      File.WriteAllText(target, "old");
      using (var staged = new RaidReportFile(target))
      {
        staged.Write(writer => writer.Write("new"), default);
        Assert.ThrowsExactly<OperationCanceledException>(() => staged.Publish(new CancellationToken(canceled: true)));
      }

      Assert.AreEqual("old", File.ReadAllText(target));
      CollectionAssert.AreEqual(new[] { target }, Directory.GetFiles(folder.FullName));

      using (var staged = new RaidReportFile(target))
      {
        staged.Write(writer => writer.Write("new"), default);
        staged.Publish(default);
      }

      Assert.AreEqual("new", File.ReadAllText(target));
      CollectionAssert.AreEqual(new[] { target }, Directory.GetFiles(folder.FullName));
    }
    finally
    {
      folder.Delete(recursive: true);
    }
  }
}
