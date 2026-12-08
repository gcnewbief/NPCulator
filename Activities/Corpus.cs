namespace NPCulator.Activities;

/// <summary>Typing material — repair-shop-flavoured paragraphs. Deterministic
/// selection comes from the run seed via ctx.Rng.</summary>
public static class Corpus
{
    public static readonly string[] Paragraphs =
    {
        "Hi, just following up on the laptop I dropped off on Tuesday. It was making a clicking noise and shutting down on its own. Any news on the diagnosis? Happy to approve the repair if it's under the estimate we discussed.",
        "Notes for the bench: unit 14 came in with intermittent wifi drops. Replaced the antenna leads, still flaky. Suspect the card itself — check if we have an AX210 in the spares bin before ordering.",
        "Dear customer, your repair is complete. The fault was a failed fan causing thermal shutdowns. We've replaced the fan, repasted the CPU, and run a 4-hour soak test with no further issues. Ready for collection.",
        "Shopping list: thermal paste, 8mm tri-lobe screws, 1TB NVMe x2, USB-C charging ports for the Dell order, and another can of contact cleaner. Also remind Dan about the anti-static mat replacement.",
        "The quick brown fox jumps over the lazy dog. How vexingly quick daft zebras jump! Pack my box with five dozen liquor jugs. Sphinx of black quartz, judge my vow.",
        "To whoever handles the bench tomorrow: the ThinkPad on shelf B needs a clean Windows install once the data migration finishes. License key is stuck to the bottom of the unit. Don't close the ticket until the soak test logs clean.",
        "Hi team — board meeting moved to 3pm. Agenda: intake backlog, the recurring hinge issue on the refurbs, and whether we extend the warranty period on Grade A units. Bring your numbers.",
        "Customer states the machine 'runs slow when warm'. Reproduced after 40 minutes of use — CPU throttles hard once it hits 95C. Heatsink was half detached; three of four mounting tabs are cracked. Quoting for a heatsink + fan assembly.",
        "Personal reminder: pick up milk, call the insurance about the van, and check if the courier collected Friday's batch. Also water the plants. Definitely the plants.",
        "Subject: Warranty claim #4471 — unit returned within 30 days with the same symptom. Attached the original invoice and the new soak-test log showing the failure at 2h41m. Please advise on next steps.",
        "Test notes: ran the NPC overnight on the refurb Dell. Seven hours, 1400 actions, zero faults — but the NIC watchdog logged two dropouts at 03:12 and 05:47. Swapping the card and re-running tonight.",
        "Memo: when the new intake forms arrive, bin the old triplicate pads. We've been digital-first since March and I keep finding them under the counter like a paper-based jump scare.",
    };
}
