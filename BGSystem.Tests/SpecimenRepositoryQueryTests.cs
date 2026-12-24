using BGShared.Database;
using BGShared.Models;
using BGService.Data;
using Xunit;

namespace BGSystem.Tests;

/// <summary>
/// 回归测试:标本查询的患者字段必须以"审核时填充的数据"为最终信息。
/// 已审核标本按快照字段匹配(快照为空回退主字段);未审核标本按主字段匹配。
/// </summary>
public class SpecimenRepositoryQueryTests : IDisposable
{
    private readonly string _dbPath;

    public SpecimenRepositoryQueryTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"bgtest_{Guid.NewGuid():N}.db");
        DbConnectionFactory.Initialize(_dbPath);
    }

    [Fact]
    public void Query_ByPatientName_AuditedSpecimenMatchesSnapshotOnly()
    {
        var repo = new SpecimenRepository();

        // 9911 场景:接收时是刘寿增,审核时填的是王立勇 -> 最终信息为王立勇
        long id9911 = InsertSpecimen("9911", "212751", "刘寿增", "4");
        repo.AuditWithSnapshot(id9911, "王立勇", "4", "220970", "", "", "男", "动脉", "", "tester");

        long id9912 = InsertSpecimen("9912", "220970", "王立勇", "4");
        repo.AuditWithSnapshot(id9912, "王立勇", "4", "220970", "", "", "男", "动脉", "", "tester");

        // 未审核标本:快照为空,按主字段匹配
        InsertSpecimen("9913", "212751", "刘寿增", "2");

        var liu = repo.Query(patientName: "刘寿增").Items.Select(s => s.SpecimenId).ToList();
        Assert.DoesNotContain("9911", liu);   // 已审核,快照为王立勇,不再命中刘寿增
        Assert.Contains("9913", liu);         // 未审核,主字段为刘寿增

        var wang = repo.Query(patientName: "王立勇").Items.Select(s => s.SpecimenId).ToList();
        Assert.Contains("9911", wang);
        Assert.Contains("9912", wang);
    }

    [Fact]
    public void Query_ByPatientId_AuditedSpecimenMatchesSnapshotOnly()
    {
        var repo = new SpecimenRepository();

        long id = InsertSpecimen("9921", "212751", "刘寿增", "4");
        repo.AuditWithSnapshot(id, "王立勇", "4", "220970", "", "", "男", "动脉", "", "tester");

        var oldId = repo.Query(patientId: "212751").Items.Select(s => s.SpecimenId).ToList();
        Assert.DoesNotContain("9921", oldId);

        var newId = repo.Query(patientId: "220970").Items.Select(s => s.SpecimenId).ToList();
        Assert.Contains("9921", newId);
    }

    [Fact]
    public void Query_ByBedNo_AuditedSpecimenMatchesSnapshotWithFallback()
    {
        var repo = new SpecimenRepository();

        // 已审核且快照床号已填 -> 用快照床号
        long idA = InsertSpecimen("9931", "212751", "刘寿增", "4");
        repo.AuditWithSnapshot(idA, "刘寿增", "2", "212751", "", "", "男", "动脉", "", "tester");

        // 已审核但快照床号为空 -> 回退主字段
        long idB = InsertSpecimen("9932", "212751", "李庆民", "3");
        repo.Audit(idB, "tester");

        var bed2 = repo.Query(bedNo: "2").Items.Select(s => s.SpecimenId).ToList();
        Assert.Contains("9931", bed2);
        Assert.DoesNotContain("9932", bed2);

        var bed3 = repo.Query(bedNo: "3").Items.Select(s => s.SpecimenId).ToList();
        Assert.Contains("9932", bed3);        // 回退主字段
        Assert.DoesNotContain("9931", bed3);
    }

    [Fact]
    public void Query_PendingSpecimenMatchesPatientName()
    {
        var repo = new SpecimenRepository();

        InsertSpecimen("9941", "212751", "刘寿增", "4");

        var hits = repo.Query(patientName: "刘寿增").Items.Select(s => s.SpecimenId).ToList();
        Assert.Contains("9941", hits);
    }

    [Fact]
    public void GetById_ReturnsMatchingSpecimen()
    {
        var repo = new SpecimenRepository();
        long idA = InsertSpecimen("9951", "P001", "甲", "1");
        long idB = InsertSpecimen("9952", "P002", "乙", "2");

        var a = repo.GetById(idA);
        var b = repo.GetById(idB);
        var missing = repo.GetById(idA + idB + 99999);

        Assert.NotNull(a);
        Assert.Equal("9951", a.SpecimenId);
        Assert.NotNull(b);
        Assert.Equal("9952", b.SpecimenId);
        Assert.Null(missing);
    }

    [Fact]
    public void BackupImport_PreservesSnapshotRemark()
    {
        string backupPath = Path.Combine(Path.GetTempPath(), $"bgbackup_{Guid.NewGuid():N}.db");
        try
        {
            DbConnectionFactory.Initialize(backupPath);
            var backupRepo = new SpecimenRepository();
            var spec = new Specimen
            {
                SpecimenId = "9961", SpecimenNo = "9961",
                PatientId = "P001", PatientName = "甲", BedNo = "1",
                SampleType = "动脉", ReceiveTime = DateTime.Now, TestTime = DateTime.Now,
                Status = SpecimenStatus.Pending
            };
            long id = backupRepo.Insert(spec);
            backupRepo.AuditWithSnapshot(id, "甲", "1", "P001", "", "ICU", "男", "动脉", "审核备注", "tester");

            // 目标库恢复为当前测试库，避免把备份库本身当成导入目标
            DbConnectionFactory.Initialize(_dbPath);
            var (imported, skipped) = new BackupService().ImportDatabase(backupPath);

            Assert.Equal(1, imported);
            Assert.Equal(0, skipped);
            var restored = new SpecimenRepository().GetBySpecimenId("9961");
            Assert.NotNull(restored);
            Assert.Equal("审核备注", restored.SnapshotRemark);
            Assert.Equal("ICU", restored.SnapshotDepartment);
        }
        finally
        {
            try { File.Delete(backupPath); } catch { /* 池化连接可能短暂占用 */ }
            DbConnectionFactory.Initialize(_dbPath);
        }
    }

    private long InsertSpecimen(string specimenNo, string patientId, string patientName, string bedNo)
    {
        var repo = new SpecimenRepository();
        var specimen = new Specimen
        {
            SpecimenId = specimenNo,
            SpecimenNo = specimenNo,
            PatientId = patientId,
            PatientName = patientName,
            BedNo = bedNo,
            SampleType = "动脉",
            ReceiveTime = DateTime.Now,
            TestTime = DateTime.Now,
            Status = SpecimenStatus.Pending
        };
        return repo.Insert(specimen);
    }

    public void Dispose()
    {
        try { File.Delete(_dbPath); } catch { /* 池化连接可能短暂占用,忽略 */ }
        DbConnectionFactory.DefaultDbPath = "bloodgas.db";
    }
}
