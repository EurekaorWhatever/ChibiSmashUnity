using NUnit.Framework;
using ChibiClash.EditorTools;

namespace ChibiClash.Tests
{
    /// <summary>
    /// Story type: Logic (player name export file). Evidence: automated EditMode unit test. Gate: BLOCKING.
    /// The exported player-names.csv must open correctly in a spreadsheet for every name the game allows.
    /// </summary>
    public class PlayerNamesExportTests
    {
        [Test]
        public void Csv_PlainName_Unchanged()
        {
            Assert.AreEqual("Pluto", PlayerNamesExport.Csv("Pluto"));
            Assert.AreEqual("ปลาทอง", PlayerNamesExport.Csv("ปลาทอง"));
        }

        [Test]
        public void Csv_CommaOrQuote_IsQuoted()
        {
            Assert.AreEqual("\"a,b\"", PlayerNamesExport.Csv("a,b"));
            Assert.AreEqual("\"say \"\"hi\"\"\"", PlayerNamesExport.Csv("say \"hi\""));
        }

        [Test]
        public void Csv_FormulaStart_IsNotAFormula()
        {
            Assert.AreEqual("'=SUM", PlayerNamesExport.Csv("=SUM"));
            Assert.AreEqual("'-Kira", PlayerNamesExport.Csv("-Kira"));
        }

        [Test]
        public void ToCsv_WritesHeaderAndUtcTime()
        {
            // 1 Dec 2026 12:00:00 UTC in milliseconds (boundary value: the exact time is the point)
            string csv = PlayerNamesExport.ToCsv(new[] { ("Kira", 1796126400000d), ("Pluto", 0d) });
            Assert.AreEqual("name,claimed_at_utc\nKira,2026-12-01 12:00:00\nPluto,\n", csv);
        }
    }
}
