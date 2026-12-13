using ScanChecklist.Core;
using NUnit.Framework;

namespace ScanChecklist.Tests
{
    [TestFixture]
    public class ChecklistTests
    {
        // The rules of the task (todo/scan-checklist-tz.md, item 4)

        [Test]
        public void Full_scan_has_no_mark_whatever_is_on_board()
        {
            Assert.AreEqual(Verdict.Full, Checklist.Judge(100, true, false));
            Assert.AreEqual(Verdict.Full, Checklist.Judge(100, true, true));
            Assert.AreEqual(Verdict.Full, Checklist.Judge(100, false, false));
        }

        [Test]
        public void Almost_full_is_not_full()
        {
            // SCANsat gives at most 99.9 while a cell is left (SCANUtil.getCoveragePercentage)
            Assert.AreEqual(Verdict.Missing, Checklist.Judge(99.9, true, false));
            Assert.AreEqual(Verdict.Missing, Checklist.Judge(99.6, true, false));
            Assert.AreEqual(Verdict.OnBoard, Checklist.Judge(99.99, true, true));
        }

        [Test]
        public void Scanner_not_unlocked_has_no_mark()
        {
            Assert.AreEqual(Verdict.NotUnlocked, Checklist.Judge(12.5, false, false));
            Assert.AreEqual(Verdict.NotUnlocked, Checklist.Judge(0, false, false));
        }

        [Test]
        public void Unlocked_scanner_is_green_on_board_red_not()
        {
            Assert.AreEqual(Verdict.OnBoard, Checklist.Judge(37.2, true, true));
            Assert.AreEqual(Verdict.Missing, Checklist.Judge(37.2, true, false));
            Assert.AreEqual(Verdict.Missing, Checklist.Judge(0, true, false));
        }

        [Test]
        public void Unknown_coverage_still_marks()
        {
            Assert.AreEqual(Verdict.Missing, Checklist.Judge(double.NaN, true, false));
            Assert.AreEqual(Verdict.OnBoard, Checklist.Judge(double.NaN, true, true));
            Assert.AreEqual(Verdict.NotUnlocked, Checklist.Judge(double.NaN, false, true));
        }

        [Test]
        public void Percent_is_cut_not_rounded()
        {
            Assert.AreEqual("100", Checklist.Percent(100, true));
            Assert.AreEqual("99,9", Checklist.Percent(99.96, true));
            Assert.AreEqual("99.9", Checklist.Percent(99.9, false));
            Assert.AreEqual("37,2", Checklist.Percent(37.29, true));
            Assert.AreEqual("0,0", Checklist.Percent(0, true));
            Assert.AreEqual("0,0", Checklist.Percent(-0.5, true));
            Assert.IsNull(Checklist.Percent(double.NaN, true));
        }

        [Test]
        public void Km_of_scanner_altitudes()
        {
            Assert.AreEqual("7,5", Checklist.Km(7500, true));
            Assert.AreEqual("7.5", Checklist.Km(7500, false));
            Assert.AreEqual("75", Checklist.Km(75000, true));
            Assert.AreEqual("0", Checklist.Km(0, true));
            Assert.AreEqual("5", Checklist.Km(5000, true));
            Assert.AreEqual("1 125", Checklist.Km(1125000, true));
            Assert.AreEqual("7 500", Checklist.Km(7500000, false));
            Assert.AreEqual("?", Checklist.Km(double.NaN, true));
        }

        [Test]
        public void Rows_are_the_nine_scans_with_names()
        {
            Assert.AreEqual(9, ScanTypes.Rows.Length);
            int all = 0;
            foreach (int t in ScanTypes.Rows)
            {
                Assert.IsNotNull(ScanTypes.Name(t), $"type {t}");
                all |= t;
            }
            Assert.AreEqual(511, all);   // SCANtype.Everything_SCAN
        }
    }
}
