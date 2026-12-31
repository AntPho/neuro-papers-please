// WORDS THAT ARE DRAWN INTO A PICTURE: the small print in the rulebook, notes, flyers and so on.
//
// For these pages the game only has a picture with the words in it, and no text. A player can read them, so here they
// are for Neuro, copied word for word. She gets them like all other text: when that page is open on the desk.

static class Print
{
    // The paper, and the page or picture if it has more than one. What is between ( ) is a picture without words.
    static readonly Dictionary<string, string> texts = new()
    {
        // The rulebook
        ["Rules/idcard"] = "Issued to all Arstotzkan citizens.",
        ["Rules/idsupplement"] = "Issued to all qualified foreigners. For verification of foreigner's physical appearance. " +
            "Verify thumbprint only when fingerprint record is available. This is a short-issue document - verify expiration carefully.",
        ["Rules/accesspermit"] = "This document replaces entry permit and identity supplement.",
        ["Rules/workpermit"] = "Issued to all qualified foreign labor.",
        ["Rules/diplomaticauth"] = "Validate seal with country page.",
        ["Rules/asylumgrant"] = "Always verify fingerprints.",
        ["Rules/vaccinecert"] = "Polio vaccination required for all entrants. No exceptions.",
        ["Rules/confiscation"] = "Drop passport in confiscation drawer. Passport must be confiscated before detaining.",
        // These are pictures on several pages, and can be selected
        ["Rules/SealRequired"] = "Document must have a seal",
        ["Rules/DiploAccess"] = "Authorization must grant access to Arstotzka",
        ["Rules/IssuingCity"] = "Passport ISS. field must be valid",

        // The explanations in the bulletin
        ["Bulletin/passporttut"] = "Pay attention to passport nationality.",
        ["Bulletin/boothtut"] = "Inspector's Booth: Shutter, Counter, Rule Book, Audio Transcript, Bulletin Storage, Time & Date (a labelled picture of your booth)",
        ["Bulletin/correlatetut"] = "Highlight two pieces of discrepant information from INSPECT mode to enable interrogation.",
        ["Bulletin/missingtut"] = "Missing documents can be correlated by highlighting counter and pertinent entry in rule book.",
        ["Bulletin/ruletut"] = "Correlate pertinent entry in rule book with violating information to enable further options.",
        ["Bulletin/contratut"] = "Correlate discovered weapons and contraband with rulebook entry.",
        ["Bulletin/guntut"] = "Weapons Protocol. When alarm sounds: Drop key on tumbler to unlock weapon. Select gun, aim and fire. Time is short. Act fast.",
        ["Bulletin/filertut"] = "Passport Confiscation. Altan district: Verify ALTAN resident on id. Drop passport in confiscation drawer. " +
            "If arresting, confiscate before detaining.",

        // Documents
        ["VaccineCert"] = "Vax valid for 3 years.",
        ["DiplomaticAuth"] = "Unconditional access to all named Council of Nations member states must be granted upon presentation. This document has no expiry.",
        ["IdentityRecord"] = "Applicant's fingerprints and claimed name/alias must match this record.",
        ["HintMissing"] = "This entrant has no documents. To proceed, use INSPECT mode to interrogate. Review page 2 of today's bulletin for full instructions.",
        ["Pezpert"] = "PRE-APPROVED, OK. STAMP HERE. Costava, Jorji. 1923.5.31. MEN. Bestburg. 2013.10.1. COBRASTAN. 1234-OKOK (all drawn by hand)",
        ["SecondPassport"] = "KOLECHIA (a passport with a photo of the same person)",

        // Notes, and things that people give her
        ["BrothelFlyer"] = "The Pink Vice. 1-603-4 East Grestin. For all your fantasies",
        ["BrothelHelp"] = "A man named Dari Ludum promised me and my sister good work in Arstotzka. I do not trust him. I am afraid he will take my passport " +
            "and force me to work at brothel. He is in line today. Please do something.",
        ["LoveSong/1"] = "You are hot like fire",
        ["LoveSong/2"] = "Object of desire",
        ["LoveSong/3"] = "Wrap my heart in wire",
        ["LoveSong/4"] = "Approve my visa",
        ["BizCard/front"] = "Meskor Engineering. Messof Anegovych, Director. Telephone 8780-5520",
        ["BizCard/back"] = "We need engineers. Will beat .gov pay. Contact now 8780-5520",
        ["GymFlyer"] = "Underweight? Weak? Tired? Join best gym! Get Big Town, East Grestin",
        ["ForgeryFlyer/front"] = "Need forged Obristan docs? \"It looks so real!\" \"Approved for entry!\" Fair rates! No questions asked! Fast turnaround! Conditions on back",
        ["ForgeryFlyer/back"] = "Pricing (each): Passport 20, Entry Ticket 5. For a passport, client must provide existing Obristan passport to be modified with new info. " +
            "Service at border Arstotzka/Obristan. Ask for Timofei Wee",
        ["SpyDocs/back"] = "Mating Habits of Lesser Kolechian Waterfowl. A full report. Ministry of Information",
        ["SpyDocsFake/back"] = "Mating Habits of Lesser Kolechian Waterfowl. A full report. Ministry of Information",
        ["VictimPhoto/front"] = "(a photo of a little girl with a stuffed animal in her arms)",
        ["VictimPhoto/back"] = "I love you daddy",
        ["Locket/closed"] = "(a heart with the face of a woman on it)",
        ["Locket/open"] = "To Sergiu from your Elisa. I Love You Always",
        ["PoliceBadge"] = "Ministry of Information, Office of Investigation. East Grestin Division, Special Investigator M. Vonel",
        ["PoliceEzic"] = "(a drawing of a sign: a square with rays around it, like a sun)",
        ["EzicIntro/front"] = "EZIC (with a sign above it: a square with rays around it, like a sun)",
        ["EzicGrid"] = "(a black sheet with rows of letters that make no sense, like a secret code)",
        ["EzicHoles"] = "EZIC (a black card with small holes in it)",
        ["EzicPort"] = "EZIC (a black card with small holes in it)",

        // Her own things
        ["SonDrawing"] = "Arstoka Hero. papa. hang on wall (a child drew a red bird, and a man with a sword and a gun)",
        ["FamilyPhoto"] = "1980. Hang on wall (a photo of five people in a frame)",
        ["Arskickers"] = "Arstotzka Arskickers. Division 1 champs. Hang on wall"
    };

    // The words on a page or picture, or null if there aren't any. A paper with one page has no name for it.
    public static string? Text(string paper, string? page) =>
        texts.GetValueOrDefault(string.IsNullOrEmpty(page) || page == "none" ? paper : $"{paper}/{page}");

    // Papers that can be selected as a whole in inspect mode, because of what is written on them.
    public static bool IsFact(string paper) => paper is "BrothelHelp" or "Pezpert" or "SecondPassport";
}
