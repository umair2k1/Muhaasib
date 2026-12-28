package com.muhaasib.ocr

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.math.BigDecimal

/**
 * Reproduces exact bounding-box geometry for all 6 printed supplier bill template families
 * (and their sub-variants) plus a handwritten slip, asserting Option A math accuracy and
 * dealer-price blank-MRP rules.
 */
class InvoiceTemplatesTest {

    private fun span(text: String, left: Int, top: Int, right: Int, bottom: Int = top + 20) =
        OcrSpan(text = text, box = OcrBox(left = left, top = top, right = right, bottom = bottom))

    private fun docFromRows(rows: List<List<OcrSpan>>, width: Int = 1600, height: Int = 2200): OcrDocument {
        val allSpans = rows.flatten()
        val rawText = rows.joinToString("\n") { row -> row.joinToString(" ") { it.text } }
        return OcrDocument(pages = listOf(OcrPage(width, height, allSpans)), rawText = rawText)
    }

    @Test
    fun tally_a_jain_corporation_extracts_mrp_rate_disc_hsn_gst_and_round_off() {
        val doc = docFromRows(
            listOf(
                listOf(span("JAIN CORPORATION", 60, 40, 380)),
                listOf(span("GSTIN/UIN:", 60, 80, 180), span("27AALPJ3962F1ZK", 190, 80, 410)),
                listOf(span("Invoice No", 850, 80, 960), span("Dated", 1100, 80, 1180)),
                listOf(span("1971", 850, 110, 930), span("18-Dec-26", 1100, 110, 1240)),
                listOf(
                    span("Sl", 40, 260, 75),
                    span("Description of Goods", 120, 260, 420),
                    span("HSN/SAC", 620, 260, 730),
                    span("Quantity", 760, 260, 860),
                    span("Rate", 900, 260, 980),
                    span("Rate", 1040, 260, 1110),
                    span("per", 1135, 260, 1175),
                    span("Disc. %", 1200, 260, 1290),
                    span("Amount", 1380, 260, 1490),
                ),
                listOf(span("No", 40, 285, 75), span("(Incl. of Tax)", 880, 285, 1020)),
                listOf(
                    span("1", 45, 340, 65),
                    span("LAOPALA NOVO CUP REGULAR (SET OF 6)", 120, 340, 560),
                    span("70134900", 620, 340, 730),
                    span("3.00 NO", 765, 340, 860),
                    span("375.00", 900, 340, 990),
                    span("317.80", 1040, 340, 1120),
                    span("NO", 1135, 340, 1175),
                    span("46 %", 1210, 340, 1280),
                    span("514.84", 1390, 340, 1490),
                ),
                listOf(span("OUTPUT CGST @9%", 420, 410, 650), span("9 %", 1130, 410, 1180), span("46.34", 1390, 410, 1490)),
                listOf(span("OUTPUT SGST @9%", 420, 440, 650), span("9 %", 1130, 440, 1180), span("46.34", 1390, 440, 1490)),
                listOf(span("R/OFF (SALES)", 420, 470, 610), span("0.00", 1390, 470, 1490)),
                listOf(span("Total", 500, 520, 580), span("₹ 607.52", 1370, 520, 1490)),
                listOf(span("HSN/SAC", 80, 600, 190), span("Taxable Value", 300, 600, 460), span("CGST Rate", 500, 600, 620), span("SGST Rate", 760, 600, 880)),
                listOf(span("70134900", 80, 635, 190), span("514.84", 350, 635, 450), span("9%", 520, 635, 570), span("9%", 780, 635, 830)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("tally_a", parsed.templateId)
        assertEquals("27AALPJ3962F1ZK", parsed.supplierGstin)
        assertEquals("1971", parsed.supplierInvoiceNo)
        assertEquals("2026-12-18", parsed.purchaseDateIso)
        assertEquals("INVOICED", parsed.documentClassification)
        assertEquals(1, parsed.lines.size)
        val line = parsed.lines[0]
        assertEquals(BigDecimal("3.00"), line.qty)
        assertEquals(BigDecimal("375.00"), line.mrp)
        assertEquals(BigDecimal("317.80"), line.purchaseRate)
        assertEquals(BigDecimal("438.56"), line.lineDiscount)
        assertEquals(BigDecimal("18.00"), line.gstRate)
        assertTrue(line.isTaxCreditable)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)
    }

    @Test
    fun tally_b_jain_distributors_uses_inline_gst_rate() {
        val doc = docFromRows(
            listOf(
                listOf(span("TAX SALES", 650, 30, 850)),
                listOf(span("JAIN DISTRIBUTORS", 60, 70, 380)),
                listOf(span("GSTIN/UIN:", 60, 100, 180), span("27BGGPJ7164M1ZV", 190, 100, 420)),
                listOf(span("Invoice No.", 850, 100, 960), span("Dated", 1120, 100, 1200)),
                listOf(span("1287", 850, 130, 930), span("08-Dec-26", 1120, 130, 1260)),
                listOf(
                    span("Sl", 40, 260, 75),
                    span("Description of Goods", 110, 260, 400),
                    span("HSN/SAC", 560, 260, 670),
                    span("GST", 690, 260, 745),
                    span("Quantity", 780, 260, 880),
                    span("Rate", 920, 260, 1000),
                    span("Rate", 1070, 260, 1140),
                    span("Per", 1160, 260, 1210),
                    span("Disc. %", 1230, 260, 1320),
                    span("Amount", 1390, 260, 1490),
                ),
                listOf(span("No.", 40, 285, 80), span("Rate", 690, 285, 745), span("(Incl. of Tax)", 895, 285, 1030)),
                listOf(
                    span("1", 45, 340, 65),
                    span("ASIAN SMART TIFFIN CARRIER 4", 110, 340, 500),
                    span("39241010", 560, 340, 670),
                    span("18%", 690, 340, 745),
                    span("1 NOS", 785, 340, 875),
                    span("1031.00", 915, 340, 1015),
                    span("873.73", 1065, 340, 1145),
                    span("NOS", 1160, 340, 1210),
                    span("47 %", 1240, 340, 1310),
                    span("463.08", 1390, 340, 1490),
                ),
                listOf(span("Less:", 100, 420, 170), span("ROUND OFF", 460, 420, 600), span("(-)0.44", 1390, 420, 1490)),
                listOf(span("Total", 460, 470, 540), span("1 NOS", 785, 470, 875), span("₹ 546.00", 1370, 470, 1490)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("tally_b", parsed.templateId)
        assertEquals("1287", parsed.supplierInvoiceNo)
        assertEquals("2026-12-08", parsed.purchaseDateIso)
        assertEquals(BigDecimal("-0.44"), parsed.otherAdjustments)
        val line = parsed.lines[0]
        assertEquals(BigDecimal("1031.00"), line.mrp)
        assertEquals(BigDecimal("873.73"), line.purchaseRate)
        assertEquals(BigDecimal("18.00"), line.gstRate)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)
    }

    @Test
    fun tally_c_namo_e_tail_leaves_mrp_blank_for_dealer_price() {
        val doc = docFromRows(
            listOf(
                listOf(span("NAMO E TAIL PRIVATE LIMITED", 60, 40, 460)),
                listOf(span("GSTIN/UIN:", 60, 80, 180), span("27AAHCN7251N1ZW", 190, 80, 420)),
                listOf(span("Invoice No.", 850, 80, 960), span("Dated", 1120, 80, 1200)),
                listOf(span("NAMO/26-27/996", 850, 110, 1060), span("5-Dec-26", 1120, 110, 1250)),
                listOf(
                    span("Sl", 40, 260, 75),
                    span("Description of Goods", 120, 260, 420),
                    span("HSN/SAC", 620, 260, 730),
                    span("Quantity", 760, 260, 860),
                    span("Rate", 900, 260, 980),
                    span("per", 1020, 260, 1070),
                    span("Sch", 1100, 260, 1160),
                    span("Cash", 1220, 260, 1290),
                    span("Amount", 1380, 260, 1490),
                ),
                listOf(span("No", 40, 285, 75), span("Disc", 1100, 285, 1160), span("Disc", 1220, 285, 1290)),
                listOf(span("1", 45, 340, 65), span("VIEZO-ZEVY 1 5.5L AIR FRYER", 120, 340, 500), span("85167990", 620, 340, 730), span("1 NOS", 770, 340, 860), span("3,675.00", 890, 340, 1000), span("NOS", 1020, 340, 1070), span("15.25 %", 1090, 340, 1190), span("3,114.56", 1380, 340, 1490)),
                listOf(span("2", 45, 375, 65), span("VIEZO-ZEVY 1 3.5L AIR FRYER", 120, 375, 500), span("85167990", 620, 375, 730), span("1 NOS", 770, 375, 860), span("2,890.00", 890, 375, 1000), span("NOS", 1020, 375, 1070), span("15.25 %", 1090, 375, 1190), span("2,449.28", 1380, 375, 1490)),
                listOf(span("3", 45, 410, 65), span("VIEZO-BLENQ 1 2L AIR FRYER", 120, 410, 500), span("85167990", 620, 410, 730), span("1 NOS", 770, 410, 860), span("2,370.00", 890, 410, 1000), span("NOS", 1020, 410, 1070), span("15.25 %", 1090, 410, 1190), span("2,008.58", 1380, 410, 1490)),
                listOf(span("Less", 120, 470, 180), span("Rounded Off", 420, 470, 600), span("(-)0.46", 1380, 470, 1490)),
                listOf(span("Total", 420, 520, 500), span("3 NOS", 770, 520, 860), span("₹ 8,935.00", 1360, 520, 1490)),
                listOf(span("HSN/SAC", 80, 600, 190), span("Taxable Value", 300, 600, 460), span("CGST Rate", 500, 600, 620), span("SGST Rate", 760, 600, 880)),
                listOf(span("7990", 80, 635, 140), span("7,572.42", 350, 635, 450), span("9%", 520, 635, 570), span("9%", 780, 635, 830)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("tally_c", parsed.templateId)
        assertEquals(3, parsed.lines.size)
        // Dealer price MUST leave MRP blank!
        assertTrue(parsed.lines.all { it.mrp == null })
        assertEquals(BigDecimal("3675.00"), parsed.lines[0].purchaseRate)
        assertEquals(BigDecimal("560.44"), parsed.lines[0].lineDiscount)
        assertEquals(BigDecimal("18.00"), parsed.lines[0].gstRate)
        assertTrue(parsed.mathVerified)
    }

    @Test
    fun tally_d_hm_appliances_is_unbilled_non_gst() {
        val doc = docFromRows(
            listOf(
                listOf(span("TAX SALES", 650, 30, 850)),
                listOf(span("H M APPLIANCES", 60, 70, 320)),
                listOf(span("Invoice No.", 850, 80, 960), span("Dated", 1120, 80, 1200)),
                listOf(span("102", 850, 110, 920), span("04-Nov-26", 1120, 110, 1260)),
                listOf(
                    span("Sl.", 40, 260, 80),
                    span("Description of Goods", 140, 260, 440),
                    span("Quantity", 840, 260, 940),
                    span("Rate", 1010, 260, 1080),
                    span("Per", 1120, 260, 1170),
                    span("Disc. %", 1210, 260, 1300),
                    span("Amount", 1380, 260, 1490),
                ),
                listOf(span("1", 45, 320, 65), span("EVERYDAY PULSE 1000W", 140, 320, 460), span("1 NOS", 850, 320, 940), span("2850.00", 1000, 320, 1100), span("NOS", 1120, 320, 1170), span("2,850.00", 1380, 320, 1490)),
                listOf(span("Total", 700, 420, 780), span("1 NOS", 850, 420, 940), span("₹ 2,850.00", 1360, 420, 1490)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("tally_d", parsed.templateId)
        assertEquals("UNBILLED", parsed.documentClassification)
        assertEquals(BigDecimal("0.00"), parsed.lines[0].gstRate)
        assertFalse(parsed.lines[0].isTaxCreditable)
        assertNull(parsed.lines[0].mrp)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)
    }

    @Test
    fun marg_a_aryan_distributors_cascading_discounts_match_to_zero() {
        val doc = docFromRows(
            listOf(
                listOf(span("ARYAN DISTRIBUTORS", 500, 30, 900)),
                listOf(span("GSTIN : 27AJHPD1112A1Z7", 520, 70, 880)),
                listOf(span("Invoice No. : CG/8718", 950, 120, 1260)),
                listOf(span("Date : 17/12/2026", 950, 150, 1220)),
                listOf(
                    span("SrNo", 40, 260, 100),
                    span("Product Name", 130, 260, 380),
                    span("HSN/SAC", 520, 260, 630),
                    span("Qty", 660, 260, 720),
                    span("Rate", 760, 260, 830),
                    span("Trade", 870, 260, 950),
                    span("Special", 990, 260, 1080),
                    span("Other", 1120, 260, 1190),
                    span("GST %", 1230, 260, 1320),
                    span("Amount", 1380, 260, 1490),
                ),
                listOf(span("Disc.", 870, 285, 950), span("Disc.", 990, 285, 1080), span("Disc.", 1120, 285, 1190)),
                listOf(span("1", 50, 340, 70), span("MIL PRO ALUMINIUM P.C. I/L 3LTR", 130, 340, 490), span("76151011", 520, 340, 630), span("1.00", 660, 340, 720), span("1990.00", 755, 340, 845), span("40.00%", 870, 340, 955), span("4.76%", 1120, 340, 1195), span("5.00", 1240, 340, 1310), span("1990.00", 1380, 340, 1490)),
                listOf(span("Sub Total", 1000, 430, 1130), span("1990.00", 1380, 430, 1490)),
                listOf(span("Trade Disc", 1000, 460, 1130), span("796.00", 1380, 460, 1490)),
                listOf(span("Other Disc", 1000, 490, 1130), span("56.83", 1380, 490, 1490)),
                listOf(span("CGST", 1000, 520, 1080), span("28.43", 1380, 520, 1490)),
                listOf(span("SGST", 1000, 550, 1080), span("28.43", 1380, 550, 1490)),
                listOf(span("Round off", 1000, 580, 1120), span("0.00", 1380, 580, 1490)),
                listOf(span("Grand Total", 1000, 620, 1160), span("1,194.03", 1370, 620, 1490)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("marg_a", parsed.templateId)
        assertEquals("CG/8718", parsed.supplierInvoiceNo)
        assertEquals("2026-12-17", parsed.purchaseDateIso)
        assertNull(parsed.purchaseDiscount) // already represented per-line!
        val line = parsed.lines[0]
        assertEquals(BigDecimal("1990.00"), line.mrp)
        assertEquals(BigDecimal("1990.00"), line.purchaseRate)
        assertEquals(BigDecimal("852.83"), line.lineDiscount)
        assertEquals(BigDecimal("5.00"), line.gstRate)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)
    }

    @Test
    fun marg_c_mahavir_leaves_mrp_blank_for_dp() {
        val doc = docFromRows(
            listOf(
                listOf(span("M/S MAHAVIR AGENCIES", 500, 30, 920)),
                listOf(span("Invoice No. : GR/2942", 1000, 90, 1300)),
                listOf(span("Date : 19/12/2026", 1000, 120, 1280)),
                listOf(
                    span("S.No.", 40, 220, 100),
                    span("PRODUCT NAME", 130, 220, 420),
                    span("HSN", 560, 220, 630),
                    span("D.P.", 670, 220, 740),
                    span("Qty.", 780, 220, 840),
                    span("Rate", 880, 220, 950),
                    span("Disc.", 990, 220, 1070),
                    span("GST%", 1110, 220, 1190),
                    span("Amount", 1300, 220, 1420),
                ),
                listOf(span("1", 50, 280, 70), span("QUADRA-6,8,12 (3 PCS SET)", 130, 280, 500), span("39249090", 545, 280, 650), span("441.00", 665, 280, 750), span("2", 795, 280, 825), span("373.73", 875, 280, 960), span("18.0", 1115, 280, 1185), span("747.46", 1300, 280, 1420)),
                listOf(span("GSTIN No : 27AENPV1030Q1ZW", 60, 380, 450)),
                listOf(span("Sub Total", 1000, 410, 1130), span("747.46", 1300, 410, 1420)),
                listOf(span("Grand Total", 1000, 480, 1160), span("882.00", 1300, 480, 1420)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("marg_c", parsed.templateId)
        assertNull(parsed.lines[0].mrp) // D.P. is dealer price!
        assertEquals(BigDecimal("373.73"), parsed.lines[0].purchaseRate)
        assertEquals(BigDecimal("18.00"), parsed.lines[0].gstRate)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)
    }

    @Test
    fun busy_tax_bhagwati_metals_applies_invoice_level_cgst_sgst() {
        val doc = docFromRows(
            listOf(
                listOf(span("GSTIN : 27AELPR6553G1Z1", 60, 30, 380)),
                listOf(span("Bhagwati Metals", 560, 70, 900)),
                listOf(span("Invoice No. : 571", 920, 120, 1200)),
                listOf(span("Dated : 03-12-2026", 920, 150, 1220)),
                listOf(
                    span("..N.", 40, 260, 95),
                    span("Description of Goods", 130, 260, 430),
                    span("HSN/SAC Code", 620, 260, 770),
                    span("Qty.", 810, 260, 880),
                    span("Unit", 910, 260, 970),
                    span("Price", 1040, 260, 1120),
                    span("AMT(₹)", 1320, 260, 1440),
                ),
                listOf(span("1.", 45, 320, 75), span("GRAND PLATE 13\"", 130, 320, 400), span("732393", 640, 320, 740), span("3.65", 815, 320, 880), span("Kgs.", 910, 320, 970), span("429.00", 1030, 320, 1130), span("1,565.85", 1310, 320, 1440)),
                listOf(span("Add : CGST", 400, 430, 560), span("@", 860, 430, 890), span("2.50 %", 930, 430, 1020), span("39.15", 1320, 430, 1440)),
                listOf(span("Add : SGST", 400, 460, 560), span("@", 860, 460, 890), span("2.50 %", 930, 460, 1020), span("39.15", 1320, 460, 1440)),
                listOf(span("Add : Rounded Off (+)", 400, 490, 660), span("0.85", 1320, 490, 1440)),
                listOf(span("Grand Total", 760, 540, 920), span("3.65 Unit", 960, 540, 1100), span("₹ 1,645.00", 1290, 540, 1440)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("busy_tax", parsed.templateId)
        assertEquals(BigDecimal("3.65"), parsed.lines[0].qty)
        assertEquals("kg", parsed.lines[0].unit)
        assertEquals(BigDecimal("5.00"), parsed.lines[0].gstRate)
        assertEquals(BigDecimal("0.85"), parsed.otherAdjustments)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)
    }

    @Test
    fun vyapar_modern_apsara_derives_excl_rate_and_matches_taxable_to_zero() {
        val doc = docFromRows(
            listOf(
                listOf(span("APSARA KITCHENWARE", 60, 40, 420)),
                listOf(span("GSTIN: 27AHVPA6669D1ZZ", 60, 80, 380)),
                listOf(span("Invoice No.: AK/26-27/1256", 960, 120, 1340)),
                listOf(span("Date: 06 Nov,2026", 960, 150, 1260)),
                listOf(
                    span("#", 40, 250, 65),
                    span("Item Name", 90, 250, 260),
                    span("HSN", 430, 250, 490),
                    span("Qty", 540, 250, 600),
                    span("MRP", 660, 250, 720),
                    span("Price", 770, 250, 840),
                    span("Disc", 890, 250, 950),
                    span("Taxable Amt", 1000, 250, 1130),
                    span("Total Tax", 1180, 250, 1290),
                    span("Amount", 1360, 250, 1460),
                ),
                listOf(span("1", 45, 310, 65), span("6980 Hybrid Flat Tava 30cm", 90, 310, 400), span("73239390", 420, 310, 520), span("1.0 PCS", 535, 310, 620), span("4080", 655, 310, 725), span("₹4,080.00", 750, 310, 865), span("50.0%", 885, 310, 960), span("1942.86", 1015, 310, 1120), span("₹97.14 (5%)", 1160, 310, 1310), span("₹2,040.00", 1350, 310, 1470)),
                listOf(span("Grand Total", 1000, 420, 1170), span("2040.00", 1350, 420, 1470)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("vyapar_modern", parsed.templateId)
        assertEquals("2026-11-06", parsed.purchaseDateIso)
        val line = parsed.lines[0]
        assertEquals(BigDecimal("4080.00"), line.mrp)
        assertEquals(BigDecimal("3885.71"), line.purchaseRate)
        assertEquals(BigDecimal("1942.85"), line.lineDiscount)
        assertEquals(BigDecimal("5.00"), line.gstRate)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)
    }

    @Test
    fun bajaj_dms_bhagwati_electric_leaves_mrp_blank_and_uses_rate_wo_gst() {
        val doc = docFromRows(
            listOf(
                listOf(span("BHAGWATI ELECTRIC HOUSE", 60, 40, 460)),
                listOf(span("GSTIN/UIN:27CLJPA9370D1Z4", 60, 80, 420)),
                listOf(span("Invoice No: BEL26-27/1252", 950, 80, 1320)),
                listOf(span("Dated: 24/OCT/2026", 950, 110, 1280)),
                listOf(
                    span("SNo", 40, 220, 85),
                    span("Description Of Goods", 105, 220, 380),
                    span("HSN Code", 560, 220, 660),
                    span("GST", 685, 220, 740),
                    span("Rate w Gst", 760, 220, 875),
                    span("Rate w/o Gst", 900, 220, 1030),
                    span("Qty", 1055, 220, 1105),
                    span("Amount", 1125, 220, 1210),
                    span("Sch%", 1230, 220, 1290),
                    span("Sch val", 1310, 220, 1390),
                    span("Line Amount", 1410, 220, 1540),
                ),
                listOf(span("1", 45, 280, 65), span("Edge High Speed 1200mm Brown", 105, 280, 480), span("84145120", 560, 280, 660), span("18.00", 680, 280, 745), span("1,550.52", 765, 280, 870), span("1,314.00", 905, 280, 1020), span("2", 1065, 280, 1095), span("2628.00", 1125, 280, 1215), span("0.00", 1235, 280, 1285), span("0.00", 1320, 280, 1380), span("2628.00", 1420, 280, 1530)),
                listOf(span("Gross Amount", 900, 360, 1070), span("2,628.00", 1420, 360, 1530)),
                listOf(span("CGST", 900, 390, 980), span("236.52", 1420, 390, 1530)),
                listOf(span("SGST", 900, 420, 980), span("236.52", 1420, 420, 1530)),
                listOf(span("Round Off", 900, 450, 1020), span("-0.04", 1420, 450, 1530)),
                listOf(span("Total Amount", 900, 490, 1080), span("3,101.00", 1420, 490, 1530)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("bajaj_dms", parsed.templateId)
        assertEquals("2026-10-24", parsed.purchaseDateIso)
        assertNull(parsed.lines[0].mrp) // Rate w Gst is dealer price -> blank MRP!
        assertEquals(BigDecimal("1314.00"), parsed.lines[0].purchaseRate)
        assertEquals(BigDecimal("18.00"), parsed.lines[0].gstRate)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)
    }

    @Test
    fun simple_memo_om_sai_ram_no13_handles_undiscounted_amount_dis_percent_quirk() {
        val doc = docFromRows(
            listOf(
                listOf(span("|| Om Sai Ram ||", 520, 30, 820), span("CASH / CREDIT MEMO", 920, 40, 1220)),
                listOf(span("No : 13", 100, 100, 220), span("Date : 08-12-2026", 980, 100, 1260)),
                listOf(span("Party : SHAVNI BOMBAY STEEL", 100, 135, 500)),
                listOf(
                    span("S.N.", 80, 220, 140),
                    span("Description of Goods", 180, 220, 480),
                    span("Qty.", 720, 220, 790),
                    span("Unit", 820, 220, 890),
                    span("Price", 940, 220, 1020),
                    span("Dis%", 1090, 220, 1170),
                    span("Amount(₹)", 1260, 220, 1420),
                ),
                listOf(span("1.", 90, 280, 120), span("MP 3 BR RANGER", 180, 280, 430), span("1.00", 720, 280, 790), span("Pcs.", 820, 280, 890), span("7,050.00", 925, 280, 1045), span("0.00%", 1090, 280, 1180), span("7,050.00", 1280, 280, 1420)),
                listOf(span("2.", 90, 315, 120), span("MELOWARE SOLITAIRE D/SET", 180, 315, 500), span("1.00", 720, 315, 790), span("Pcs.", 820, 315, 890), span("2,275.00", 925, 315, 1045), span("10.00%", 1085, 315, 1185), span("2,275.00", 1280, 315, 1420)),
                listOf(span("3.", 90, 350, 120), span("CELEBRATION DIMOND D/SET 40 PC", 180, 350, 560), span("1.00", 720, 350, 790), span("Pcs.", 820, 350, 890), span("2,065.00", 925, 350, 1045), span("10.00%", 1085, 350, 1185), span("2,065.00", 1280, 350, 1420)),
                listOf(span("4.", 90, 385, 120), span("MELOWARE PORELAINA D/SET", 180, 385, 510), span("1.00", 720, 385, 790), span("Pcs.", 820, 385, 890), span("2,175.00", 925, 385, 1045), span("10.00%", 1085, 385, 1185), span("2,175.00", 1280, 385, 1420)),
                listOf(span("5.", 90, 420, 120), span("POWER GOLD IMMERSION 1500", 180, 420, 530), span("6.00", 720, 420, 790), span("Pcs.", 820, 420, 890), span("190.00", 940, 420, 1045), span("0.00%", 1090, 420, 1180), span("1,140.00", 1280, 420, 1420)),
                listOf(span("Total", 1040, 500, 1120), span("14,705.00", 1270, 500, 1420)),
                listOf(span("Disc.", 1040, 530, 1120), span("651.50", 1300, 530, 1420)),
                listOf(span("Add : Packing", 480, 560, 660), span("0.50", 1320, 560, 1420)),
                listOf(span("Grand Total ₹", 960, 600, 1160), span("14,054.00", 1270, 600, 1420)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("memo_om_sai_ram", parsed.templateId)
        assertEquals("13", parsed.supplierInvoiceNo)
        assertEquals("UNBILLED", parsed.documentClassification)
        assertNull(parsed.purchaseDiscount) // NOT double-subtracted!
        assertEquals(BigDecimal("227.50"), parsed.lines[1].lineDiscount)
        assertEquals(BigDecimal("206.50"), parsed.lines[2].lineDiscount)
        assertEquals(BigDecimal("217.50"), parsed.lines[3].lineDiscount)
        assertEquals(BigDecimal("0.50"), parsed.otherAdjustments)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)
    }

    @Test
    fun simple_memo_mahalaxmi_anjali_parses_ref_no_freight_and_negative_round_off() {
        val doc = docFromRows(
            listOf(
                listOf(span("MAHALAXMI-ANJALI", 100, 40, 560)),
                listOf(span("REF.N : ANJ1507", 100, 90, 360), span("Date : 13-11-2026", 940, 90, 1260)),
                listOf(span("Party : CHAWANI BOMBAY STEEL", 100, 140, 540)),
                listOf(
                    span("S.N.", 80, 220, 140),
                    span("Description of Goods", 180, 220, 500),
                    span("Qty.", 720, 220, 790),
                    span("Unit", 820, 220, 890),
                    span("Price", 980, 220, 1080),
                    span("Amount", 1240, 220, 1380),
                ),
                listOf(span("1.", 90, 280, 120), span("CHAINA PLATE 22 G 10", 180, 280, 490), span("3.020", 710, 280, 800), span("Kgs.", 820, 280, 890), span("280.00", 980, 280, 1090), span("845.60", 1250, 280, 1380)),
                listOf(span("Add : Freig", 350, 380, 520), span("20.00", 1270, 380, 1380)),
                listOf(span("Less : Round", 350, 415, 530), span("0.60", 1270, 415, 1380)),
                listOf(span("Grand Total", 840, 470, 1040), span("865.00", 1260, 470, 1380)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("memo_mahalaxmi", parsed.templateId)
        assertEquals("ANJ1507", parsed.supplierInvoiceNo)
        assertEquals(BigDecimal("20.00"), parsed.freight)
        assertEquals(BigDecimal("-0.60"), parsed.otherAdjustments)
        assertEquals(BigDecimal("3.020"), parsed.lines[0].qty)
        assertEquals("kg", parsed.lines[0].unit)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)
    }

    @Test
    fun credit_memo_982_ignores_qty_net_and_merges_wrapped_descriptions() {
        val doc = docFromRows(
            listOf(
                listOf(span("Credit Memo", 560, 40, 790), span("Date :03.11.2026", 980, 40, 1280)),
                listOf(span("BOMBAY STEEL", 100, 100, 380)),
                listOf(
                    span("S/N", 60, 190, 120),
                    span("Product", 150, 190, 310),
                    span("Qty Net", 760, 190, 880),
                    span("Qty", 940, 190, 1010),
                    span("Rate", 1100, 190, 1180),
                    span("Amount", 1300, 190, 1440),
                ),
                listOf(span("10", 65, 250, 105), span("HARSH BR KALAI HANDI/TOP/KADAI", 150, 250, 620), span("10.555", 770, 250, 880), span("4.625 KG", 920, 250, 1060), span("1650.00", 1090, 250, 1210), span("7631.25", 1300, 250, 1440)),
                listOf(span("/LAGAN/TASLA (H)/*N30", 150, 280, 470)),
                listOf(span("Total Item 1", 60, 370, 220), span("Credit", 880, 370, 970), span("Total :", 1020, 370, 1120), span("7631.25", 1300, 370, 1440)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("credit_memo_weight", parsed.templateId)
        assertNull(parsed.supplierName) // buyer at top must not be mistaken for supplier!
        assertEquals(1, parsed.lines.size)
        val line = parsed.lines[0]
        assertTrue(line.rawDescription.contains("/LAGAN/TASLA (H)/*N30"))
        assertEquals(BigDecimal("4.625"), line.qty)
        assertEquals("kg", line.unit)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)
    }

    @Test
    fun estimate_cr15_leaves_supplier_blank_and_adds_packing_charge() {
        val doc = docFromRows(
            listOf(
                listOf(span("ESTIMATE", 560, 30, 760)),
                listOf(span("M/s. RAJ STEEL JAFAR NGR", 80, 80, 460), span("NO : CR / 15", 760, 90, 960), span("DATE : 22/10/2026", 1120, 90, 1420)),
                listOf(
                    span("PARTICULARS", 80, 180, 340),
                    span("PACK", 720, 180, 820),
                    span("QTY", 880, 180, 960),
                    span("RATE", 1040, 180, 1140),
                    span("AMOUNT", 1260, 180, 1420),
                ),
                listOf(span("KROMA CAPS/HMR-3(12LRE)", 80, 240, 480), span("PC", 740, 240, 790), span("1.000", 880, 240, 975), span("1,430.00", 1030, 240, 1160), span("1,430.00", 1260, 240, 1420)),
                listOf(span("(GANGOTRI)", 80, 270, 250)),
                listOf(span("Gross Amount", 860, 360, 1080), span("1,430.00", 1260, 360, 1420)),
                listOf(span("PACKING", 860, 400, 1010), span("8.00", 1320, 400, 1420)),
                listOf(span("Net Amount", 860, 450, 1060), span("1,438.00", 1260, 450, 1420)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals("estimate_pack", parsed.templateId)
        assertNull(parsed.supplierName)
        assertEquals("CR/15", parsed.supplierInvoiceNo)
        assertEquals("UNBILLED", parsed.documentClassification)
        assertTrue(parsed.lines[0].rawDescription.contains("(GANGOTRI)"))
        assertEquals(BigDecimal("8.00"), parsed.otherAdjustments)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)
    }

    @Test
    fun handwritten_slip_returns_unverified_so_ai_fallback_or_manual_entry_triggers() {
        val doc = docFromRows(
            listOf(
                listOf(span("Rough Estimate No. 603", 100, 40, 460), span("2/11/26", 800, 40, 950)),
                listOf(span("2 kadai 450", 100, 120, 350)),
                listOf(span("total 900", 100, 220, 300)),
            ),
        )
        val parsed = InvoiceTemplates.parse(doc)
        assertNull(parsed.templateId)
        assertFalse(parsed.mathVerified)
    }

    @Test
    fun parseQtyAndUnit_handles_thousands_commas() {
        val (q1, u1) = InvoiceTemplates.parseQtyAndUnit("1,000 pcs", isDotMatrix = false)
        assertEquals(BigDecimal("1000"), q1)
        assertEquals("pcs", u1)

        val (q2, u2) = InvoiceTemplates.parseQtyAndUnit("1,250.5 kg", isDotMatrix = false)
        assertEquals(BigDecimal("1250.5"), q2)
        assertEquals("kg", u2)

        val (q3, u3) = InvoiceTemplates.parseQtyAndUnit("1,00,000 NOS", isDotMatrix = false)
        assertEquals(BigDecimal("100000"), q3)
        assertEquals("NOS", u3)
    }

    @Test
    fun parsePercent_handles_100_percent_and_rejects_rupee_amounts_or_over_100() {
        assertEquals(BigDecimal("100"), InvoiceTemplates.parsePercent("100%", isDotMatrix = false))
        assertEquals(BigDecimal("100.00"), InvoiceTemplates.parsePercent("100.00%", isDotMatrix = false))
        assertEquals(BigDecimal("18.0"), InvoiceTemplates.parsePercent("18.0", isDotMatrix = false))
        assertNull(InvoiceTemplates.parsePercent("125%", isDotMatrix = false))
        assertNull(InvoiceTemplates.parsePercent("125.00", isDotMatrix = false))
        assertNull(InvoiceTemplates.parsePercent("₹45.00", isDotMatrix = false))
        assertNull(InvoiceTemplates.parsePercent("Rs. 18", isDotMatrix = false))
    }

    @Test
    fun disc_column_three_digit_rupee_value_is_not_parsed_as_twelve_percent() {
        val doc = docFromRows(
            listOf(
                listOf(span("TEST TRADERS", 60, 40, 320)),
                listOf(span("Invoice No: TT-9", 900, 40, 1200), span("Date: 10-12-2026", 900, 70, 1200)),
                listOf(
                    span("Description of Goods", 120, 200, 420),
                    span("Qty", 660, 200, 720),
                    span("Rate", 800, 200, 880),
                    span("Disc. %", 960, 200, 1060),
                    span("Amount", 1240, 200, 1380),
                ),
                listOf(
                    span("STEEL POT", 120, 260, 340),
                    span("1", 675, 260, 705),
                    span("1000.00", 790, 260, 900),
                    span("125.00", 960, 260, 1060),
                    span("1000.00", 1240, 260, 1380),
                ),
                listOf(span("Net Payable", 960, 360, 1140), span("1000.00", 1240, 360, 1380)),
            ),
        )

        val parsed = InvoiceTemplates.parse(doc)
        assertEquals(1, parsed.lines.size)
        assertEquals(BigDecimal("0.00"), parsed.lines[0].lineDiscount)
        assertEquals(BigDecimal("1000.00"), parsed.printedBillTotal)
        assertTrue(parsed.mathVerified)
    }

    @Test
    fun freight_rejects_vehicle_plate_and_phone_but_parses_real_freight() {
        val noiseDoc = docFromRows(
            listOf(
                listOf(span("ABC SUPPLIERS", 60, 40, 320)),
                listOf(span("Invoice No: A-1", 900, 40, 1200), span("Date: 11-12-2026", 900, 70, 1200)),
                listOf(
                    span("Description of Goods", 120, 200, 420),
                    span("Qty", 660, 200, 720),
                    span("Rate", 820, 200, 900),
                    span("Amount", 1240, 200, 1380),
                ),
                listOf(span("MIXER JAR", 120, 260, 300), span("1", 675, 260, 705), span("500.00", 815, 260, 915), span("500.00", 1240, 260, 1380)),
                listOf(span("Transport: MH04AB1234", 120, 340, 480)),
                listOf(span("Freight Phone: 9820123456", 120, 370, 500)),
                listOf(span("Bill Total", 960, 420, 1120), span("500.00", 1240, 420, 1380)),
            ),
        )
        val noiseParsed = InvoiceTemplates.parse(noiseDoc)
        assertNull(noiseParsed.freight)
        assertEquals(BigDecimal("500.00"), noiseParsed.printedBillTotal)
        assertTrue(noiseParsed.mathVerified)

        val validFreightDoc = docFromRows(
            listOf(
                listOf(span("ABC SUPPLIERS", 60, 40, 320)),
                listOf(span("Invoice No: A-2", 900, 40, 1200), span("Date: 11-12-2026", 900, 70, 1200)),
                listOf(
                    span("Description of Goods", 120, 200, 420),
                    span("Qty", 660, 200, 720),
                    span("Rate", 820, 200, 900),
                    span("Amount", 1240, 200, 1380),
                ),
                listOf(span("MIXER JAR", 120, 260, 300), span("1", 675, 260, 705), span("500.00", 815, 260, 915), span("500.00", 1240, 260, 1380)),
                listOf(span("Freight Charges: 150.00", 700, 340, 1380)),
                listOf(span("Amount Payable", 920, 400, 1140), span("650.00", 1240, 400, 1380)),
            ),
        )
        val freightParsed = InvoiceTemplates.parse(validFreightDoc)
        assertEquals(BigDecimal("150.00"), freightParsed.freight)
        assertEquals(BigDecimal("650.00"), freightParsed.printedBillTotal)
        assertTrue(freightParsed.mathVerified)
    }

    @Test
    fun footer_parses_negative_discounts_and_total_label_variants() {
        val doc1 = docFromRows(
            listOf(
                listOf(span("XYZ STORE", 60, 40, 300)),
                listOf(span("Invoice No: X-1", 900, 40, 1200), span("Date: 12-12-2026", 900, 70, 1200)),
                listOf(
                    span("Description of Goods", 120, 200, 420),
                    span("Qty", 660, 200, 720),
                    span("Rate", 820, 200, 900),
                    span("Amount", 1240, 200, 1380),
                ),
                listOf(span("THERMOS FLASK", 120, 260, 360), span("1", 675, 260, 705), span("1000.00", 810, 260, 920), span("1000.00", 1240, 260, 1380)),
                listOf(span("Less: Discount", 800, 340, 1020), span("-50.00", 1260, 340, 1380)),
                listOf(span("Invoice Total", 800, 390, 1020), span("950.00", 1260, 390, 1380)),
            ),
        )
        val parsed1 = InvoiceTemplates.parse(doc1)
        assertEquals(BigDecimal("50.00"), parsed1.purchaseDiscount)
        assertEquals(BigDecimal("950.00"), parsed1.printedBillTotal)
        assertTrue(parsed1.mathVerified)

        val doc2 = docFromRows(
            listOf(
                listOf(span("XYZ STORE", 60, 40, 300)),
                listOf(span("Invoice No: X-2", 900, 40, 1200), span("Date: 12-12-2026", 900, 70, 1200)),
                listOf(
                    span("Description of Goods", 120, 200, 420),
                    span("Qty", 660, 200, 720),
                    span("Rate", 820, 200, 900),
                    span("Amount", 1240, 200, 1380),
                ),
                listOf(span("THERMOS FLASK", 120, 260, 360), span("1", 675, 260, 705), span("1000.00", 810, 260, 920), span("1000.00", 1240, 260, 1380)),
                listOf(span("Discount", 800, 340, 980), span("(-) 50.00", 1230, 340, 1380)),
                listOf(span("Total Payable", 800, 390, 1020), span("950.00", 1260, 390, 1380)),
            ),
        )
        val parsed2 = InvoiceTemplates.parse(doc2)
        assertEquals(BigDecimal("50.00"), parsed2.purchaseDiscount)
        assertEquals(BigDecimal("950.00"), parsed2.printedBillTotal)
        assertTrue(parsed2.mathVerified)
    }

    @Test
    fun igst_invoice_verifies_using_inter_state_tax_calculation() {
        val doc = docFromRows(
            listOf(
                listOf(span("INTERSTATE METALS", 60, 40, 420)),
                listOf(span("GSTIN: 24AAACI1234F1Z5", 60, 80, 400)),
                listOf(span("Invoice No: IG-1", 900, 80, 1220), span("Date: 14-12-2026", 900, 110, 1220)),
                listOf(
                    span("Description of Goods", 120, 220, 420),
                    span("HSN", 540, 220, 610),
                    span("Qty", 660, 220, 720),
                    span("Rate", 820, 220, 900),
                    span("Amount", 1240, 220, 1380),
                ),
                listOf(span("BRASS ITEM", 120, 280, 320), span("7418", 540, 280, 610), span("1", 675, 280, 705), span("100.10", 815, 280, 910), span("100.10", 1250, 280, 1380)),
                listOf(span("Add : IGST @ 5.00 %", 700, 350, 1020), span("5.01", 1270, 350, 1380)),
                listOf(span("Net Payable", 760, 410, 980), span("105.11", 1250, 410, 1380)),
            ),
        )
        val parsed = InvoiceTemplates.parse(doc)
        assertEquals(BigDecimal("5.00"), parsed.lines[0].gstRate)
        assertTrue(parsed.mathVerified)
        assertEquals(BigDecimal("0.00"), parsed.mathDiscrepancy)

        val strictVerify = InvoiceMathVerifier.verify(
            lines = parsed.lines,
            printedBillTotal = BigDecimal("105.11"),
            isInterState = true,
            tolerance = BigDecimal.ZERO,
        )
        assertTrue(strictVerify.verified)
        assertEquals(BigDecimal("5.01"), strictVerify.computedTaxTotal)
    }

    @Test
    fun missing_invoice_number_falls_back_to_unbilled_and_marks_lines_non_creditable() {
        val doc = docFromRows(
            listOf(
                listOf(span("JAIN CORPORATION", 60, 40, 380)),
                listOf(span("GSTIN/UIN:", 60, 80, 180), span("27AALPJ3962F1ZK", 190, 80, 410)),
                listOf(span("Dated", 1100, 80, 1180), span("18-Dec-26", 1100, 110, 1240)),
                listOf(
                    span("Sl", 40, 260, 75),
                    span("Description of Goods", 120, 260, 420),
                    span("HSN/SAC", 620, 260, 730),
                    span("Quantity", 760, 260, 860),
                    span("Rate", 900, 260, 980),
                    span("Rate", 1040, 260, 1110),
                    span("per", 1135, 260, 1175),
                    span("Disc. %", 1200, 260, 1290),
                    span("Amount", 1380, 260, 1490),
                ),
                listOf(span("No", 40, 285, 75), span("(Incl. of Tax)", 880, 285, 1020)),
                listOf(
                    span("1", 45, 340, 65),
                    span("LAOPALA CUP SET", 120, 340, 460),
                    span("70134900", 620, 340, 730),
                    span("1.00 NO", 765, 340, 860),
                    span("118.00", 900, 340, 990),
                    span("100.00", 1040, 340, 1120),
                    span("NO", 1135, 340, 1175),
                    span("0%", 1210, 340, 1280),
                    span("100.00", 1390, 340, 1490),
                ),
                listOf(span("OUTPUT CGST @9%", 420, 410, 650), span("9 %", 1130, 410, 1180), span("9.00", 1390, 410, 1490)),
                listOf(span("OUTPUT SGST @9%", 420, 440, 650), span("9 %", 1130, 440, 1180), span("9.00", 1390, 440, 1490)),
                listOf(span("Total", 500, 520, 580), span("₹ 118.00", 1370, 520, 1490)),
            ),
        )
        val parsed = InvoiceTemplates.parse(doc)
        assertNull(parsed.supplierInvoiceNo)
        assertEquals("UNBILLED", parsed.documentClassification)
        assertFalse(parsed.lines[0].isTaxCreditable)
    }

    @Test
    fun ai_json_preserves_3dp_qty_and_marks_no_formal_invoice_non_creditable() {
        val noFormalJson = """
            {
              "supplierName": "Local Supplier",
              "documentClassification": "NO_FORMAL_INVOICE",
              "printedBillTotal": "545.75",
              "lines": [
                {"rawDescription": "Steel Wire", "qty": "4.625", "unit": "kg", "purchaseRate": "100.00", "gstRate": "18"},
                {"rawDescription": "Copper Strip", "qty": "1.2346", "unit": "kg", "purchaseRate": "50.00", "gstRate": "18"}
              ]
            }
        """.trimIndent()
        val parsedNoFormal = OnDeviceGenAiInvoiceExtractor.parseAiJson(noFormalJson)
        assertNotNull(parsedNoFormal)
        assertEquals(BigDecimal("4.625"), parsedNoFormal!!.lines[0].qty)
        assertEquals(BigDecimal("1.235"), parsedNoFormal.lines[1].qty)
        assertFalse(parsedNoFormal.lines[0].isTaxCreditable)
        assertFalse(parsedNoFormal.lines[1].isTaxCreditable)

        val invoicedJson = """
            {
              "supplierName": "Registered Supplier",
              "supplierInvoiceNo": "INV-99",
              "documentClassification": "INVOICED",
              "lines": [
                {"rawDescription": "Steel Wire", "qty": "2.125", "unit": "kg", "purchaseRate": "100.00", "gstRate": "18"}
              ]
            }
        """.trimIndent()
        val parsedInvoiced = OnDeviceGenAiInvoiceExtractor.parseAiJson(invoicedJson)
        assertNotNull(parsedInvoiced)
        assertEquals(BigDecimal("2.125"), parsedInvoiced!!.lines[0].qty)
        assertTrue(parsedInvoiced.lines[0].isTaxCreditable)
    }
}
