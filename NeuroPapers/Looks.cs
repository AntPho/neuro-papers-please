// WHAT A PLAYER SEES: describes the pictures in words, because Neuro only gets text.
//
// Everything here comes from what the game draws: the parts of a face, the shape of a seal, the wall chart.
// It never asks whether something is right. Dates, names and numbers are left for Neuro to compare.

using play.day;

static class Looks
{
    public const string NoSeal = "(there is no seal here)";

    // The person in the booth, for example "looks like a man, about 180 cm tall on the wall chart. You notice: Balding, Glasses".
    public static string Person(BoothEnv boothEnv)
    {
        if (boothEnv.traveler is not { face: { } face } traveler) return "the traveller's face";
        var details = Details(face);
        return $"the traveller looks like {Sex(face.spec.male)}, about {traveler.get_heightInCm()} cm tall on the wall chart" +
            (details == "" ? "" : $". You notice: {details}");
    }

    // A picture or seal on a paper, or null if there is nothing to say about it.
    // path = its name in inspect mode, such as Passport/Face. value = what the text says now: (picture) or (seal).
    public static string? Picture(BoothEnv boothEnv, string? path, string value)
    {
        if (path == null || boothEnv.traveler is not { face: { } face } traveler) return null;
        var slash = path.IndexOf('/');
        if (slash < 0) return null;
        var (paper, fact) = (path[..slash], path[(slash + 1)..]);

        if (fact.StartsWith("Emblem/"))
        {
            var status = boothEnv.getEmblemStatus(paper, fact);
            return status == null ? null : status.getTag() switch
            {
                "NONE" => NoSeal,
                "INCORRECT" => "(seal, it looks different from the rulebook)",
                _ => "(seal, it looks the same as in the rulebook)"
            };
        }
        // Easy to miss in text, because the look and the passport come in different messages. Nothing is said if they fit together.
        // This isn't always a mistake in the passport: some people only look different. A search can tell.
        if (paper == "Passport" && fact == "Gender" && value is ("M" or "F") && (value == "M") != face.spec.male)
            return $"{value} (this doesn't look right, the person in front of you looks like {Sex(face.spec.male)})";
        if (value != "(picture)") return null;
        if (fact is "Fingerprints" or "Thumbprint") return Prints(boothEnv, paper, path);
        // Only says something if somebody on the wanted list has the same face. Whether that means anything is up to her.
        if (paper == "Bulletin" && fact.StartsWith("Criminal"))
            return Wanted(boothEnv, path) == face.spec.toString() ? "(picture, this looks like the person in front of you)" : null;
        if (paper == "Photo") return fact switch
        {
            "HeadFront" => $"(picture: the head of the person in front of you, looks like {Sex(face.spec.male)})",
            "BodyFront" => $"(picture: the body looks like {Sex(traveler.male)}'s)",
            "HeadBack" => "(picture: the back of the head)",
            "BodyBack" => "(picture: the back of the body)",
            "ContrabandBack" => "(picture: something is taped to the back)",
            "ContrabandBackLegL" => "(picture: something is taped to the left leg)",
            "ContrabandBackLegR" => "(picture: something is taped to the right leg)",
            _ => null
        };
        if (fact == "Face") return Photo(boothEnv, path, traveler) switch
        {
            true => "(photo, it shows the same face as the person in front of you)",
            false => "(photo, it shows a different face than the person in front of you)",
            null => null
        };
        return null;
    }

    // Every fingerprint is one of ten patterns, and the text of the game is the numbers of the five patterns that are drawn.
    // Compares the prints that were just taken with the papers of this traveller, as soon as both have been open on the desk.
    // It only says whether they look the same. What that means is up to her, and she still has to inspect it.
    static string? Prints(BoothEnv boothEnv, string paper, string path)
    {
        const string Taken = "Fingerprints";
        if (paper != Taken)
            return !Auto.WasRead(Taken) || Same(boothEnv, path) is not { } same ? null
                : $"(picture, {(same ? "the same as" : "different from")} the {(path.EndsWith("/Thumbprint") ? "thumb of the " : "")}fingerprints you took)";
        var looks = new[] { "IdentityRecord/Fingerprints", "AsylumGrant/Fingerprints", "IdSupplement/Thumbprint" }
            .Where(p => Auto.WasRead(p[..p.IndexOf('/')])).Select(p => (Path: p, Same: Same(boothEnv, p))).Where(p => p.Same != null)
            .Select(p => $"{(p.Same == true ? "the same as" : "different from")} {p.Path}").ToList();
        return looks.Count == 0 ? null : $"(picture, {string.Join(", ", looks)})";
    }

    // Whether these prints look like the ones that were taken. Null if one of them isn't there.
    static bool? Same(BoothEnv boothEnv, string path)
    {
        var (taken, other) = (boothEnv.getFactValueText("Fingerprints/Fingerprints", ""), boothEnv.getFactValueText(path, ""));
        if (string.IsNullOrEmpty(taken) || string.IsNullOrEmpty(other)) return null;
        return path.EndsWith("/Thumbprint") ? taken[0] == other[0] : taken == other;  // only the thumb is drawn there
    }

    // The face in one of the pictures on the wanted list. Its value is the number of the criminal.
    static string? Wanted(BoothEnv boothEnv, string path) =>
        boothEnv.day?.criminals is { } criminals && int.TryParse(boothEnv.getFactValueText(path, ""), out var number) && number >= 0 && number < criminals.length
            ? criminals.__get(number)?.TryCast<Criminal>()?.faceSpec?.toString() : null;

    static string Sex(bool male) => male ? "a man" : "a woman";

    // Whether the photo shows the same face, part by part. Null if we can't tell.
    static bool? Photo(BoothEnv boothEnv, string path, Traveler traveler)
    {
        // The game writes down which face to draw, or VALID for the traveller's own photo. Even
        // that one can look different, for example when they wear glasses now.
        var drawn = boothEnv.getFactValueText(path, "");
        var photo = drawn == "VALID" ? traveler.docFace?.spec?.toString() : drawn;
        var person = traveler.face.spec.toString();
        return string.IsNullOrEmpty(photo) || string.IsNullOrEmpty(person) ? null : photo == person;
    }

    // What stands out in a face, in the game's own words: "Short Hair", "Mustache", "Glasses"...
    static string Details(data.Face face)
    {
        var known = face.meta?.decorationYes;
        if (known == null) return "";
        return string.Join(", ", new[] { "head", "eyes", "mouth" }.Select(part => known.get(part)?.ToString())
            .Where(text => !string.IsNullOrWhiteSpace(text)).Distinct());
    }
}
