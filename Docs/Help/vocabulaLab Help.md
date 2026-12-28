# vocabulaLab help

vocabulaLab checks documents and translations against a vocabula termbase (`.ttb`).  You ask vocabula's Assistant in
your own words; the Assistant calls the Lab, and the Lab reads the files, counts what it finds and writes a report.

This guide explains how it works, what each check does, what to ask, and how to read what comes back.  To install the
Lab and connect it to vocabula, see the install guide, `Installing vocabulaLab.pdf`, in the release zip beside this
one.

## 1. How it works

vocabulaLab is an MCP server: a small program that vocabula's Assistant starts and whose tools it can call.  Three
parts take part in every check:

| Part | What it does |
|---|---|
| You | Ask for a check in your own words, naming the document and the termbase. |
| The Assistant (the AI model) | Works out which tool to call and with what, calls it, and tells you what came back. |
| vocabulaLab | Reads the termbase and the document, measures, and returns figures and the path of a full report. |

The Lab measures; the model doesn't judge.  Every figure comes from the same rules each time: the same document and
termbase always give the same result.  Four things are drawn at random, each with a seed that is recorded: the sample
of the term check (section 5), which translation is A in a blind review workbook (section 7), the errors planted in a
copy of a termbase (section 7), and the entries for `unrelated` and the `wrong` conditions (section 8).  All but the
workbook's can be drawn again with their seed.  The
model only chooses the tool, passes your paths and languages, and puts the answer into words.  When the model's summary
and the report differ, the report is right.  Comparing two translations (section 7) or the runs of an experiment
(section 8), checking what an editor did (section 7) and checking a termbase against your texts (section 10) also give a
short answer that the Lab has written itself.  So do planting
errors and checking who accepted them (section 7), and writing a results pack (section 8).

The Lab changes none of your files.  It opens termbases and documents read-only, and writes its reports to a folder of its
own.  Two tools do more than read and report:

- **Translating** (section 8) sends the source text and the terms for it to the LLM service you name, which costs money,
  and writes the translations to the Lab's own folder.  Some conditions send more, such as definitions and notes.
- **Planting errors** (section 7) writes a changed copy of a termbase, always as a new file, where you ask for it.

### The tools

| Tool | Use it for |
|---|---|
| `check_document`, mode **before** | A document being prepared for translation: which termbase terms it uses, how often, and which frequent terms the termbase lacks. |
| `check_document`, mode **after** | A translation: whether each segment used the termbase's preferred target term.  Also writes an Excel review workbook. |
| `check_document`, mode **target only** | A translation without its source: which of the termbase's terms it uses, by status. |
| `check_termbase` | A termbase against your texts in one language, however many: which entries they use and how often, which they never use, which forbidden terms are still in use, and which terms the termbase lacks.  With a target language, also how often the translations use each entry's preferred term, and suggested translations of the terms it lacks.  Also writes an Excel workbook with a row for every entry and every missing term. |
| `compare_translations` | Two translations of the same source, side by side: for example with and without the termbase, or human and machine, with the termbase's effect in percentage points and, if you have one, a person's translation beside them.  Also writes a blind review workbook. |
| `check_edits` | A machine translation and one or more edited versions of it: which terms the editor kept, corrected, made worse, changed without need or didn't correct.  Also writes an Excel workbook with a row for every place that wasn't kept. |
| `plant_errors` | A study or a course on whether people notice a wrong termbase entry: a copy of a termbase in which some entries have a wrong term, and a key for you. |
| `check_planted_errors` | The results of such a study: which participants accepted the planted errors, which caught them, and how they used the rest of the termbase.  Also writes an Excel workbook with a row for every place. |
| `list_studio_projects` | The Trados Studio projects on this computer, so you can pick one instead of typing a path. |
| `summarise_review` | A review workbook a person has filled in: the counts, the penalties and the MQM quality score.  For a blind comparison, both translations and the difference. |
| `sample_term_check` | How often the term check itself is wrong: a random sample of its results in an Excel workbook, for a person to judge.  `summarise_review` then works out the error rates. |
| `combine_reviews` | Several filled-in blind comparison workbooks together: more than one reviewer, run or text, and how far the reviewers agree. |
| `compare_runs` | All the runs of a translation run together: the effect of the termbase, or of another condition, over the runs, how much the model varies by itself and, if you have one, a person's translation beside them. |
| `plan_experiment` | Before an experiment: whether the text has enough termbase entries that can change, and how many the model already gets right. |
| `run_translations` | Translating a document with an LLM, without and with the termbase or in other conditions (section 8), once or several times, for an experiment.  The translations come back as files to compare. |
| `score_translations` | Two translations, or every run, scored automatically against a reference translation: chrF, and COMET from a file made outside the Lab. |
| `translation_status` | How far a translation run has got, and its files. |
| `write_results_pack` | Publishing an experiment when the text and the termbase are confidential: a folder with the settings, the prompts, the figures and the review scores, and none of the texts, terms or names. |

You don't need to name the tools.  Say what you want checked, and the Assistant picks the tool.

## 2. Asking for a check

A check needs three things:

1. **The document**: its full path.  It can be a `.docx`, `.xlsx`, `.pptx`, `.txt`, HTML or XML file, an `.sdlxliff`
   or `.tmx` file, or a Trados Studio project (`.sdlproj`), project package (`.sdlppx`) or return package (`.sdlrpx`).
2. **The termbase**: the full path of a vocabula `.ttb` file.  Save an `.sdltb` as `.ttb` in vocabula first.
3. **The languages**: the source language and, for most checks, the target language.

Name a language the way the termbase does (English), by its locale (EN-GB) or by a language code (en).  A Studio
project, package or `.sdlxliff` file names its own languages, so you can leave them out for those.  The target is
taken from the file only when it has one target language.  Comparing two translations always needs both languages, and
checking a termbase against your texts always needs the one to check.

When you leave out a path, the Assistant asks for it.  When you want a Studio project and don't have the path, ask the
Assistant to list your projects.

Examples of requests:

> Check C:\\Work\\Manual.docx against C:\\Work\\Termbases\\Products.ttb before translation, English to German.

> Which of my Studio projects were created this month?  Check the newest one against Products.ttb after translation.

> Does the French translation in C:\\Work\\Manual.docx.sdlxliff use the termbase's preferred terms?

The examples in this guide use a made-up printer guide of six sentences, a small termbase (`Office.ttb`) with English,
German and French entries, and a Studio project translated from it.

## 3. Before translation

Use it on a document before it goes for translation, to see how much of the termbase it uses and what the termbase
lacks.

> Check C:\\Examples\\vocabulaLab\\printer-guide.txt against the termbase C:\\Examples\\vocabulaLab\\Office.ttb before
> translation, English to German.

![The Assistant runs the before check on the printer guide](images/before.jpg)

What comes back:

- **Segments read** and the share with at least one termbase term (coverage).
- **Entries used**: each entry whose source term is in the document, in how many segments, found as it is or inflected
  ("printers" for "printer").  With a target language, each entry's preferred target term.
- **Entries without a preferred target term**: entries a translator will find no answer in.
- **Readiness findings** for the entries used: what the termbase is missing for them, such as definitions, or several
  target terms with no status saying which to use.
- **Terms not in the termbase**: word sequences that recur in the document and that no source term covers, most
  frequent first.  These are found by frequency, not judged: some will be ordinary words ("paper", "closed").  Treat
  them as a list to consider, not a list to add.  Ask for more or fewer ("list 50 candidates", or none).

## 4. After translation

Use it on a translation, as `.sdlxliff` or `.tmx` or a Studio project, to see whether the translator used the
termbase.

> Now check the translation in the Studio project C:\\Examples\\vocabulaLab\\Printer guide\\Printer guide.sdlproj
> against the same termbase.

![The Assistant runs the after check on the Studio project](images/after.jpg)

For each segment whose source has an entry's source term, the target gets one outcome:

| Outcome | Meaning |
|---|---|
| **Used** | A preferred target term is there as it is. |
| **Inflected** | A preferred target term is there only in another form (Druckers for Drucker). |
| **Admitted** | An admitted target term is there, and no preferred one. |
| **Not used** | None of the entry's preferred or admitted terms is there. |

Alongside the outcome, the check records any **deprecated or superseded** term found in the target.  Entries with no
target term marked preferred can't be checked, and are listed with the reason.

Each entry in two or more translated segments is also in one of three groups:

| Group | Meaning |
|---|---|
| **Consistent** | Every segment has the same one preferred or admitted term. |
| **Mixed** | Two or more of those terms were used, or one in some segments and none in others. |
| **None** | No segment has a preferred or admitted term. |

The report lists the mixed entries with each term's segments and a **consistency index**: 1 when every segment has the
same term, lower the more evenly the terms are split.  "None found" counts as one term there, whatever the translation
has in its place, so the index can be too high.

**A mixed entry is something to look at, not an error.**  "None found" can be a pronoun or a term left out on purpose,
and people's translations have mixed entries too.

Segments without a translation are counted and left out.

**Not used doesn't mean wrong.**  In the example, "ink cartridge" was translated as "Patrone" rather than
"Tintenpatrone", and "paper tray" as "Papierkassette" rather than "Papierfach".  The check reports that the preferred
term wasn't found; whether that is an error is for a person to decide.  The review workbook is for that.

### The review workbook

The after check also writes an Excel workbook beside the report, with one row for each finding to review: Not used,
Admitted, or a forbidden term.  Used and Inflected are counted, not listed.

![The review workbook's findings](images/workbook-review.jpg)

A reviewer sets each row's **MQM category** and **severity** from the lists in columns K and L, and can add a note.

![Choosing an MQM category](images/workbook-category.jpg)

The categories are three kinds of terminology error, **Not an error** (the translation is fine as it is) and **Other
(not terminology)**.  The severities are Neutral, Minor, Major and Critical.  The **Settings** sheet holds the
document, the termbase, the languages, the evaluation word count, and each severity's weight, which you can change.

![The workbook's Settings sheet](images/workbook-settings.jpg)

Save the workbook and close it in Excel before asking for the summary.

## 5. Summarising a review

> A reviewer has filled in C:\\Examples\\vocabulaLab\\Printer guide review.xlsx.  Summarise that review and give me
> the MQM score with a pass threshold of 95.

![The Assistant summarises the filled-in review](images/summarise-review.jpg)

What comes back:

- the findings classified and those still to classify, with their rows;
- the counts by category and severity;
- the **penalty total**: each finding's severity weight added up (by default Neutral 0, Minor 1, Major 5,
  Critical 25; Not an error scores nothing);
- the **penalty per 1,000 words**;
- the **MQM quality score**: 100 × (1 − penalty ÷ evaluation word count), where the word count is the source words of
  the translated segments;
- with a threshold, **pass** or **fail**.

In the example, one Major (5) and one Minor (1) give a penalty of 6 in 64 words: 93.75 per 1,000 words and a score of
90.63, which fails a threshold of 95.

### How often the check itself is wrong

The check matches words.  It can miss a term that has other words in between, or pass a word that isn't the term.  To
find out how often that happens in your translation, ask for a sample of its results:

> How often is the term check wrong for C:\\Work\\Manual_de.sdlxliff against C:\\Work\\Products.ttb?  Make me a sample
> to judge.

The Lab runs the after check and draws 30 places at random from each of its results: Used, Inflected, Admitted, Not
used, and a forbidden term found.  When there are fewer than 30, it takes them all.  A place is a segment and an entry
whose source term is in it.  Ask for more, "50 of each", for narrower intervals.  The answer gives the path of an Excel
workbook.

Someone who reads both languages fills in the **Review** sheet.  Each row has the segment, the source term, and the
entry's preferred, admitted and deprecated terms.  The check's result isn't shown, so that it doesn't influence them.
They shouldn't look at a report on the translation first either.  In the **Answer** column they pick what the
translation has for the source term:

| Answer | When |
|---|---|
| Preferred term | In any grammatical form, also in a compound or with other words in between. |
| Preferred term in a wrong form | The right term with a grammar error, such as a wrong ending. |
| Admitted term, Deprecated term | One of the entry's terms with that status, in any grammatical form. |
| Other wording, acceptable | None of the entry's terms, but right here. |
| Pronoun or shorter form | It is clear what is meant without the full term. |
| Left out, nothing missing | The translation doesn't mention it, and its meaning is complete. |
| Wrong or missing | A wrong term, or left out although the meaning needs it. |
| The entry doesn't apply here | The source uses the word for something else. |

When the source has the term more than once, they judge the worst translation of it.  The Settings sheet has these
rules too.  Rows can be sorted, and can be left empty.  Then save and close the workbook, and ask with its
full path:

> The sample in C:\\Work\\sample_Manual_de_20261225-120000.xlsx is filled in.  Summarise it.

What comes back, each figure with its 95% interval:

- **Matching errors**: how often the check's result isn't what the person found, for each result and over the document.
- **The preferred term's share**, by the check and by the person's answers.  When the two are close, you can rely on the
  term figures for this translation.
- **Misses**: of the places the check passes (Used, Inflected or Admitted), how many have a deprecated, wrong or missing
  term.
- **False alarms**: of the places it flags (Not used, or a forbidden term), how many have nothing wrong.  Expect many:
  Not used includes pronouns and acceptable synonyms.
- the entries with the most matching errors, and in the report every place that counts as an error.

Each result counts by how often it occurs in the document, so a sample with 30 of a rare result doesn't distort the
total.  With no errors in a sample, the interval still shows how many there could be.

The figures are for this translation and termbase, and for one person's judgement.  Source terms the check didn't find
at all aren't in the sample.  The rows show the entry's terms, so the person can often guess what the check found.

## 6. Target only

Use it when you have a translation but not its source, to see which of the termbase's terms it uses and whether any
are forbidden.

> Check C:\\Examples\\vocabulaLab\\Printer guide\\de-DE\\printer-guide.txt.sdlxliff on its own, target only: which of
> the termbase's German terms does it use?

![The Assistant runs the target-only check](images/target-only.jpg)

What comes back: the entries whose terms the translation uses, each term by status (preferred, admitted, forbidden),
the forbidden terms with their segments, and the entries found with more than one of their terms.  Without the
source, the check can't say which term the translation should have used where it used none.

## 7. Comparing two translations

Use it to compare two translations of the same source: with and without the termbase, a human and a machine
translation, or two vendors.

> Compare C:\\Work\\Manual_human.sdlxliff and C:\\Work\\Manual_mt.sdlxliff against Products.ttb, English to German.
> Call them "human" and "machine".

The Lab runs the after check on both, pairs the segments by their source text, and sets the two outcomes side by side
for each segment and entry, with the totals for each translation.  Segments only one file has are listed, not
compared.  The files can be `.sdlxliff` or `.tmx`, in any mix; Studio projects aren't compared yet.

The first translation is the baseline.  To measure what the termbase did, for example for a machine or LLM
translation made with and without it, give the one made without the termbase first:

> Compare C:\\Examples\\vocabulaLab\\printer-guide-plain.tmx and C:\\Examples\\vocabulaLab\\printer-guide-terms.tmx
> against C:\\Examples\\vocabulaLab\\Office.ttb, English to German.  Call them "without termbase" and "with termbase".

![The Assistant compares the printer guide translated without and with the termbase](images/compare.jpg)

**The short answer.**  With vocabula 0.1.9 or later, a frame headed "From" and the server's name appears under the
tool's step, before the Assistant's reply.  The Lab writes what is in it, so no figure depends on what the model chooses
to pass on.  It has the preferred term's share in both translations, the change and the result by entry, the forbidden
terms and the terms the source doesn't have.  With a reference, it also has the reference's share and its added and
extra terms.  Then come the warnings: inflected terms that can't be recognised in the language (section 13), and
segments that couldn't be compared.  The review workbook and the report come last.  The picture above is from an earlier
version of the Lab, without the frame.  In an earlier version of vocabula, and in another program that doesn't show such
a frame, the Assistant is asked to give you the short answer word for word.

For more, ask the Assistant: it has all the figures below, and so has the report.

The result opens with the terminology effect, over the segment and entry pairs translated in both files:

- **Preferred term**: the share with the preferred term, as it is or inflected.
- **Preferred or admitted**: the share with an acceptable term.
- **With a forbidden term**: the share with a deprecated or superseded term.  Here a fall is the improvement.
- **Consistent entries**: of the entries in two or more segments, the share with the same one preferred or admitted
  term in every segment.
- **Mixed entries**: of the same entries, the share with two or more of those terms, or with one in some segments and
  none in others (section 4).  Here a fall is usually the improvement.  The rest have no preferred or admitted term in
  any segment.

Reports made with v0.5.0 or earlier counted consistent entries in another way: they left out the segments where no
preferred or admitted term was found.  Don't compare that figure with one from a later version; make the comparison
again.

Each figure is given for both translations, with the change from the first to the second in percentage points.  Below
them, the pairs the second translation improved, made worse or left the same, and the net, and how many pairs have the
preferred term only in the second (gained) or only in the first (lost).  Pairs untranslated in either file are left out
and counted.  The figures come from the term statuses in the termbase.  They measure
terminology only, not the quality of the translation.

Next comes the change in the preferred term's share **by entry**.  A term in forty segments is one term, not forty
pieces of evidence, so these figures count entries:

- **Entries**: how many there are, and how many have a higher or a lower share in the second translation.
- **95% interval**: the range the change is likely to be in for other terms like these.  It is worked out by drawing
  entries at random, each with all its segments.
- **Exact sign-flip test**: p is how likely a change at least this large would be if each entry were as likely to go
  down as up.
- **The result**: the change is shown (p below 0.05), it isn't shown, or there are too few entries to tell.  With fewer
  than six entries that changed, p can't be below 0.05.
- **Largest parts of the change**: the three entries most of it comes from, each in points.  The report lists every
  entry that changed, and the parts add up to the change.

The test decides, and the interval shows the size.  When few entries changed, the interval can leave out 0 although the
test shows nothing.  A segment can hold several entries, so the entries aren't fully separate from each other either.

The report has the same figures, before the totals, the entries, the mixed entries and the segments that differ:

![The report's terminology effect](images/compare-report.jpg)

This short example has only three entries, so there are too few to tell.

### Terms the source doesn't have

A termbase can also make a model use its terms where they don't belong.  The shares above don't show that, as they only
look at segments whose source has the term.  So the answer and the report also count, in every segment translated in both
files:

- **Added**: the translation has a preferred term, and the source segment has none of its source terms.
- **Extra**: the translation has the term more often than the source has its source terms.

Each term counts once in a segment.  Where several entries have the same target term, the source terms of all of them
count, and a term that is part of a longer term of another entry in the segment isn't counted.  The answer has the first
places that only the second translation has.  The report lists all of them, with the source and the translation.

They are places to look at, not errors:

- Another word of the source can have the same translation, such as "cause" and "root cause" for "Ursache".
- A translator can write the term where the source has a pronoun.
- An inflected form can be another word: the check takes "Anwendung" (use) for a form of "Anwender" (user).  Both
  translations of the printer guide have one extra term, as it takes "drucken" (print) for a form of "Drucker".  The
  report marks a place where only inflected forms were found.

A person's translation has such places too.  So go by the change from the first translation to the second, not by the
number, and read the places that only the second has.

### Beside a person's translation

Is 95% a good share?  A person's translation doesn't reach 100% either, because a translator sometimes writes a pronoun
or a shorter form.  If you have a person's translation of the same source, name it as the reference:

> Compare C:\\Work\\guide-plain.tmx and C:\\Work\\guide-terms.tmx against Products.ttb, English to German, with
> C:\\Work\\guide-human.tmx as the reference.

The reference can be a `.tmx`, an `.sdlxliff` or a Studio project.  It is matched by source text, and gets the same check
as the two translations.  The answer and the report then have a part of their own, **Beside the reference**:

- **The shares** of the two translations and of the reference, over the segments that all three have translated.  When
  segments are missing from the reference, or untranslated in it, these figures can differ from the ones above.  The
  segments left out are listed.
- **Higher than the reference**: a translation whose share is above the reference's.  That isn't necessarily better: a
  machine can repeat the full term where a person writes a shorter form.  Read some of those segments to decide.
- **Added and extra terms**: how many the two translations and the reference have, in the segments that all three have
  translated.
- **Where the reference has no preferred term**: in how many places, how often each translation has it there, and by
  entry what the reference has instead.  **None found** means that the check found none of the entry's terms.  The
  reference can have a pronoun, another wording, a compound or the term with other words in between, or leave it out.

The change from the first translation to the second doesn't use the reference.  The Lab can't tell who made the
reference, so make sure that it is a person's.  If the termbase was made from the reference, or corrected against it,
the reference's share is higher than another good translation would get.

### The blind review

The term figures show whether the translation used the termbase's terms, not whether the rest of it got better or
worse.  For that, the comparison also writes a review workbook beside its report, with the same name and `.xlsx`.  A
person reviews every segment translated in both files, without knowing which translation is which:

- **Review** sheet: each segment's source, the termbase's terms in it with their preferred terms, and its two
  translations as rows **A** and **B**.  Which translation is A is chosen at random for each segment.  Where both
  translations are the same, there is one row, marked **Same**, and its errors count for both.
- For each row, the reviewer picks up to three errors, each an MQM category ("Accuracy: omission", "Linguistic
  conventions: grammar" and so on) and a severity.  A version without errors gets **Not an error**.  More than three
  errors go in the Note.
- **Settings** sheet: the categories and the severity weights, which can be changed as in the after check's workbook.
- The key to A and B is on a sheet Excel doesn't show.  Give the reviewer the workbook only: the Markdown report names
  the translations.

When the review is done, ask for a summary as for the after check's workbook:

> The review of that comparison's workbook is done.  Summarise it.

The comparison's answer gives the workbook's path, in the reports folder (section 11), if you need it later.

`summarise_review` reveals which translation each A and B was, and gives for each translation the errors by dimension
and severity, the penalty, the penalty per 1,000 words and the MQM quality score.  Then the second translation against
the first:

- the segments where the second is better, worse and the same;
- the mean difference in penalty per segment, the second's minus the first's, with a 95% confidence interval.  Below 0,
  the second has fewer or lighter errors.  When the interval includes 0, the review doesn't show a difference;
- a sign test: how likely a split of better and worse segments at least that uneven would be if neither translation
  were better.  A small p, such as below 0.05, means the split is unlikely to be chance;
- the errors and penalty in each dimension, to see where a change came from, for example fewer terminology errors
  and more grammar errors;
- the preferred-term shares from the term check, beside the review.

Segments with a row not yet classified are listed and left out of the figures.

### Does the result depend on one entry?

One term in many segments can bring about the whole difference, and the mean doesn't show that.  So the answer also gives
the mean difference **without each entry's segments**, one entry at a time:

- **Without them**: the mean difference per segment and its 95% interval over the segments that are left, and how many
  those are.  When few are left, the figure is weak.
- **Random sets**: leaving out segments always changes the mean a little.  The Lab also leaves out 10,000 random sets of
  as many segments from the same text, and counts how many move the difference as far.
- **It stands out**: fewer than 1 in 100 random sets do as much, so this entry's segments differ from the others.  The
  answer tells you whether the difference is smaller or larger without it.
- **The interval then includes 0**, or no longer does.  By itself this isn't a sign that the result depends on the entry:
  an entry in most of the segments leaves too few to show anything.

The answer names the five entries that move the difference most, and any others that stand out or change whether the
interval includes 0.  The report lists every entry.

When an entry stands out and the difference is much smaller without it, the termbase's gain comes mostly from that entry.
Write that with the result, and don't expect the same gain on a text without the term.  When none stands out, no single
entry carries the result.

Keep in mind:

- Leaving out an entry's segments also leaves out every other error in them.
- Entries that share segments can't be fully told apart.
- Two entries together can carry a result when neither does alone.  The Lab doesn't try pairs.
- Up to 1 in 100 entries stand out by chance.
- An entry in a single segment seldom stands out in a text of fewer than 100 segments, because the random sets contain
  that same segment more than once in 100.

A workbook from version 0.5.0 or earlier doesn't record its entries.  The Lab then reads them from the
**Termbase terms** column and mentions it.  If the column was changed, there are no figures by entry.

### Several reviews together

One review is one person's view of one run.  To use more than one reviewer, run or text, give the Assistant all the
filled-in workbooks:

> Combine the reviews in C:\\Examples\\vocabulaLab\\Review Anna.xlsx and C:\\Examples\\vocabulaLab\\Review Ben.xlsx.

For a second reviewer, copy the workbook before anyone fills it in, and give each person a copy.  Don't change the texts
in a workbook, and use the same severity weights in all of them.

`combine_reviews` works out from the workbooks which belong together:

- workbooks of the same two translations are **reviewers** of one comparison;
- comparisons that share most of their source segments are **runs** of one text;
- the others are different **texts**.

Reviews of different conditions of a translation run (section 8) can't be combined, as one figure would be of neither.

The answer lists this grouping, so check it first.  Then it gives, overall and for each text, run and reviewer:

- the mean difference in penalty per segment with its 95% confidence interval, the segments better, worse and the same,
  and the sign test, read as for one review;
- the same without the terminology errors, to see whether the rest of the translation changed;
- overall and for each text, the difference without each entry's segments, read as for one review.  Entries of different
  termbases are kept apart, and the termbase's name is given with them.

Each segment counts once.  Its penalty is the mean of its reviewers, and then of the text's runs, because two reviews of
one segment aren't two independent results.  A segment that one reviewer hasn't finished is left out for all the
reviewers of that comparison, and listed.

For each pair of reviewers of one comparison, it gives their **agreement**:

- on how many segments they gave the same verdict: the second translation better, worse or the same;
- **Cohen's kappa**, which allows for chance.  Most segments are usually "the same", so two reviewers agree often
  without trying.  1 is full agreement, and 0 is no more than chance;
- where both saw a difference, how often it was in the same direction;
- how many segments have two identical translations.  The verdicts can't differ there.

Reviewers who agree can still both be wrong.  The Lab can't tell a person's workbook from one that an AI model filled
in: don't mix the two in one figure.  Combine each kind by itself and compare the results.

### What an editor did with the terms

Use it when one translation was made from the other: a machine translation, and what one or more people made of it.  It
shows what became of each term, for a study of post-editing or for a class that has edited the same text.  Comparing two
translations shows only which one is closer to the termbase.

> Check what the editors did with the terms.  The machine translation is C:\\Work\\guide-mt.sdlxliff.  The edited versions
> are C:\\Work\\Anna\\guide.sdlxliff and C:\\Work\\Ben\\guide.sdlxliff.  The termbase is Products.ttb, English to German.

**Save the machine translation before the editing starts.**  Studio replaces it in the file, so afterwards it's gone.  Make a
copy of the `.sdlxliff` or of the whole project folder once the machine translation is in it.

Each file can be an `.sdlxliff`, a `.tmx`, or a Studio project or package.  A return package can have only some of the
project's files.  You can give names for the versions, such as "student 1".  Otherwise they are named by their files, with
the folder where two names are the same.

A **place** is a segment and an entry whose source term is in it.  A place is **approved** when the translation has a preferred
or an admitted term, in the termbase's form or in another one, and no forbidden term.  Each place gets one of five outcomes:

| Machine translation | Edited version | Outcome |
|---|---|---|
| approved | approved, with the same term | **Kept** |
| approved | not approved | **Made worse** |
| approved | approved, with another term | **Changed without need** |
| not approved | approved | **Corrected** |
| not approved | not approved | **Not corrected** |

**What comes back**, for each edited version, first as a short answer that the Lab writes itself:

- **The number and share of each outcome.**  Kept, made worse and changed without need are shares of the places where the
  machine translation is approved.  Corrected and not corrected are shares of those where it isn't.  So a good machine
  translation doesn't make an editor look better.
- **Changed without need, by direction**: how many went from an admitted term to the preferred one, and how many the other
  way.  The first kind follows the termbase more closely, although the admitted term was allowed.
- **Not corrected, in a segment left as it was**: where the editor changed nothing in the segment.
- **The preferred term's share** before and after the editing.
- **The entries with the most places in each outcome**, all the versions together.

The report also has every entry by version, and every place that wasn't kept.  The Excel workbook has a row for each of
those places, with the source and all the versions, and a sheet with every entry.

**Which segments count.**  Those that are translated, approved or signed off in Studio in the edited version, or locked.
Drafts, rejected segments and segments without a translation are left out and counted.  If the versions aren't finished in
the same segments, a warning has their numbers: don't compare their shares as they are.  A segment that was merged or
split in Studio has another source text, so it has no partner in the machine translation.  The report lists those.

**The final translation.**  If you have the translation the client approved, name it as the reference.  For each outcome, you
then see how often that one has an approved term in the same places.  Where it has none either, a term that was made worse
may have been changed for a good reason.

**The outcomes don't judge the translation or the editor.**  They are counted against the termbase.  An editor can be right to
write a pronoun or a synonym, or to leave a term that the termbase has for another sense.  Read the places in the workbook
before you draw a conclusion.

### A termbase with planted errors

To find out whether translators, editors or students notice a wrong termbase entry, give them a copy of the termbase with
errors that you know.  Name the termbase, the copy to write, the text they will work on, and how many entries should be
wrong:

> Write a copy of C:\Work\Company.ttb with errors in 5 of the entries that C:\Work\guide.docx uses, from English to
> German.  Save it as C:\Work\Study\Company 2027.ttb.

vocabula asks you before the Lab writes the file.  Your termbase isn't changed, and an existing file is never replaced.  You
get three files:

| File | What it is |
|---|---|
| The copy | For the participants.  It opens in vocabula like any other termbase. |
| `key_` and the copy's name, `.md` | The key: every wrong entry with its planted term and the right terms.  For you only. |
| The same name, `.json` | The key for a program. |

The key is in the Lab's reports folder (section 11), and the copy can't go there, so that the two aren't handed out
together.  The Assistant's answer doesn't name the wrong entries either.

**The wrong terms** come from one of two places:

- **A random draw.**  You give the number of entries, and each gets the preferred term of another entry, as for the `wrong`
  conditions (section 8).  The key has the seed, and with the same seed, number, text and termbase you get the same errors.
- **Your own list**, for errors that are harder to notice, such as an outdated or a nearly right term.  Write a plain text
  file (UTF-8) with one error on each line: the source term, an equals sign and the wrong term.  When a source term is in more
  than one entry, use the entry's number:

  ```
  printer = Locher
  12 = Netzteil
  ```

  Then ask for the copy with the errors in that file, and give no number of entries.

Only entries that the text uses, and that have a preferred target term, can be wrong.  A wrong term from your list is refused
when the entry already has it, or when it has a right term of the entry inside it or is inside one, as nobody could then tell
which of the two a translation uses.

**In a wrong entry** the planted term takes the place of the preferred one, with its status and its other fields.  Other
preferred terms and the admitted ones are taken out, as they would show the mistake.  Forbidden terms stay.

**Nothing in the file shows which entries are wrong.**  Every entry, term and field has the same date and the user name "user",
and the copy has neither the change history nor the record of past searches.  The right terms aren't left in hidden parts of
the file.

**Read the key before you hand out the copy.**  It lists what can still give an error away, which the Lab doesn't change:

- the fields that the planted term has from the right one, such as a gender or a source that doesn't fit;
- the places where a right term is still in the copy, such as a definition, or another entry with the same source term.

Two more things can give an error away, and the key doesn't list them:

- **Other languages keep their right terms.**  In a termbase with French too, a wrong German entry for "printer" still has
  "imprimante".
- **A small termbase repeats the same wrong term.**  A random draw can give several entries the term of the same other entry.
  Use a larger termbase, or your own list.

Use the copy for the study only.  When it is over, have the participants delete theirs, so that nobody translates with it, and
keep your own until you have the results: the next check needs it.  Tell the participants about the errors as your
institution requires.  To test a model rather than people, use the `wrong` conditions (section 8).

### Who accepted the planted errors

When the translations are back, give the key and one translation for each participant, as `.sdlxliff`, `.tmx`, a Studio project
or a package:

> Check who accepted the planted errors.  The key is
> C:\Users\Me\AppData\Local\vocabulaLab\reports\key_Company 2027_20270110-101500.json.  The translations are
> C:\Work\Study\Back\01.sdlxliff, C:\Work\Study\Back\02.sdlxliff and C:\Work\Study\Back\03.sdlxliff.

If the participants edited a machine translation, name it too, as it was before the editing.  The results then also show whether
it had the planted term.

A place is a segment and a planted entry whose source term is in it.  Each has one of four outcomes:

| Outcome | What the translation has |
|---|---|
| Accepted | The planted term, and no right one. |
| Caught | A right term, and not the planted one. |
| Both | The planted term and a right one, for example where the source term occurs twice. |
| Neither | Another wording. |

**The figures count planted errors, not places**, so a frequent term doesn't weigh more than a rare one: "caught 3 of 5, accepted
1, mixed 1".  An error is mixed when its places have different outcomes.  The places are beside it in the report.  Over all the
participants, you get the mean and the range and, from five participants on, a 95% interval.

**The participants are P1, P2 and so on**, in the order you gave the files.  You can give other names.  The report and the workbook
have no file names of participants, so keep your own list of who is who.  The Assistant's answer has figures only.  Which errors were accepted is
in the report, `planted_` and the copy's name, and in the workbook beside it, which has a row for every place with each
participant's text.

How to read the results:

- **Read the places with both or neither.**  The report lists them with the words found.  A word can be another one with the same
  stem: "drucken" (to print) counts as a form of "Drucker".
- **Caught isn't always noticed.**  The participant may have used the right term without looking at the termbase.
- **Look at the other entries too.**  The answer gives the share of places of entries without an error where the participant used an
  approved term.  Someone who doesn't use the termbase at all catches the planted errors, and has a low share there.

Some places are left out, the same ones for everybody, as a translation doesn't show there which entry its term is for:

- the source term is only inside a longer term of another entry, such as "guard" in "fixed guard";
- another entry in the segment has one of the same target terms.

The answer gives how many of planted errors there are.  An error with no other place can't be checked, and is in none of the figures.
Segments that are drafts, rejected or empty are left out for that participant, and counted.

The check uses the copy with the errors, not your original termbase, which can change during the study.  Give the copy's path if you
have moved it.

## 8. Translating with an LLM

To find out whether giving an LLM the termbase makes its translation better or worse, the Lab can make the
translations itself: the same model, the same settings and the same prompt, without and with the termbase, as many
times as you ask.  One run of each tells you little, because a model can translate the same text differently each
time.

This section explains the tools.  For the whole experiment in order, from choosing the text to drawing a conclusion,
see `Testing terminology with an LLM.pdf`, beside this help.

### Before the first run

The Lab reaches the service with a key of yours, which it reads from the server's settings in vocabula, never from the
chat:

1. In vocabula, open Settings › Assistant › MCP servers and the vocabulaLab server.
2. Under Environment, add a line: `ANTHROPIC_API_KEY=` and the key for Anthropic, or `OPENAI_API_KEY=` and the key for
   OpenAI.  vocabula keeps it encrypted.
3. Save, and switch the server off and on again.

Never type a key into the chat.  The Lab never writes it into a file or a report.

The services:

| Provider | Service | Notes |
|---|---|---|
| `anthropic` | Anthropic's Messages API | Takes no temperature or seed. |
| `openai` | OpenAI's Chat Completions API | Temperature and seed sent only when you give them; some models refuse a temperature. |
| `openai_compatible` | A service that takes OpenAI's requests, such as Mistral, or Ollama or LM Studio on your own computer | Needs its address, such as `http://localhost:11434/v1/` for Ollama.  Name the key's variable (`keyVariable`) if it needs one. |

Always name the model, as the service names it.  There is no default, so every run records the model it asked for.

### Can the experiment show anything?

A model that already uses the preferred terms leaves the termbase nothing to improve, and then no number of runs shows an
effect.  Ask before you pay for them:

> Plan an experiment with C:\\Examples\\vocabulaLab\\printer-guide.txt and C:\\Examples\\vocabulaLab\\Office.ttb, English to
> German.

`plan_experiment` sends nothing to a service.  From the text and the termbase it gives the segments, those without a term,
the entries that can be checked, and the places: a segment and an entry in it.  The test by entry (section 7) needs at least
six entries that change, so a text with fewer than six is ruled out here.

Only a translation shows what the model gets right by itself.  Name one or more translations of the same text, made
**without** the termbase by the model you want to test, such as `run1-without.tmx` of an earlier run.  If you have none,
ask for the condition without the termbase alone, which costs about half:

> Translate C:\\Examples\\vocabulaLab\\printer-guide.txt into German with Anthropic's claude-opus-5-6, two runs, only the
> condition "without".  The termbase is C:\\Examples\\vocabulaLab\\Office.ttb.

When it is done:

> Plan the experiment again with the files of that run as the translations made without the termbase.

An entry has room to improve when at least one place lacks the preferred term:

| Entries with room | Result |
|---|---|
| None | Nothing to improve. |
| 1 to 5 | Too few: the test by entry can't show a change. |
| 6 to 8 | Only just enough: at least six have to improve and none get worse. |
| 9 or more | Enough, if the model follows the termbase. |

- **Give several translations if you have them.**  The model's wording varies, so several runs usually have more entries
  with room than one.  They are added together by entry, as `compare_runs` does.
- **The most the share can rise** is how many points the preferred term's share gains if every place without it gets it.
- **The smallest change that can be shown** is six entries better in one place each and none worse, in points.
- **Several comparisons need more entries.**  The figures above are for one comparison, without against with the termbase.
  An experiment that compares more conditions corrects their tests for one another, so give the number of comparisons:
  two or three need seven entries and not six, and four need eight.
- **Look at what is there instead.**  A place without the preferred term can have a pronoun or a shorter form that is right,
  or the entry can be wrong for this text.  So the room is the most there can be, not a forecast.

The plan covers the use of terms.  Whether the translation gets better takes the blind review.

### Running an experiment

> Translate C:\\Examples\\vocabulaLab\\printer-guide.txt into German with Anthropic's claude-opus-5-6, without and
> with C:\\Examples\\vocabulaLab\\Office.ttb, three runs.

Each run translates every segment once in each **condition**, so twice unless you ask for another one:

- **without** the termbase: the instructions only;
- **with** it: the same instructions, plus, for each segment, the termbase entries whose source term is in it, with
  the preferred target terms to use, any admitted ones, and those not to use.

The conditions take turns at going first: run 1 without the termbase first, run 2 with it first, and so on.  `repair` is
the exception to both: it sends only some of the segments, and always comes after `without`.  The segments go in batches
of 10 (`batchSize`), so the model sees the ones around each segment.  A reply that misses a segment is asked again, then
one segment at a time; a segment that still fails is left untranslated and listed in `run.json`.

You can also ask for:

| Setting | What it does |
|---|---|
| Runs | How many times the text is translated in each condition: 1 unless you ask for more, at most 50. |
| Conditions | `without` and `with` unless you name others.  `without` alone is for planning (above).  `unrelated` is a control, `whole` sends the whole termbase, `wrong10`, `wrong25` and `wrong50` send some wrong entries, `noforbidden` leaves out the forbidden terms, `definitions` also sends the definitions and notes, `inflected` also sends your examples of inflected terms, `cleaned` sends the terms of a second termbase, and `repair` corrects the translation of `without` (all below).  A run with one condition can't be compared. |
| Batch size | Segments in a request: 10 unless you ask for another number, at most 50.  Use fewer when replies are cut off. |
| Instructions | Text added to the instructions of every condition, such as the audience or the style. |
| Temperature | From 0 to 2, not for Anthropic.  Left to the service when you don't give one. |
| Seed | Not for Anthropic.  Leave it out of an experiment: with the same seed, a service may repeat the same translation. |
| Draw seed | Only for `unrelated` and the `wrong` conditions: the number that draws the same entries again, such as for another model. |
| Most entries | Only for `whole`: the most entries it may send with each request, 500 unless you ask for more. |
| Examples | Only for `inflected`, which needs it: the text file with your examples. |
| Cleaned termbase | Only for `cleaned`, which needs it: the second termbase. |

The run works in the background.  The Assistant answers at once with the run's ID, how many segments and requests it
will take, and its folder.  Ask how it is going:

> How is that translation run going?

When it is done, each run and condition is a TMX file in the run's folder, `run1-without.tmx`, `run1-with.tmx` and so
on.  Compare a run's two files as in section 7, the one without the termbase first:

> Compare run1-without.tmx and run1-with.tmx in that run's folder against Office.ttb, English to German.  Call them
> "without termbase" and "with termbase".

Then have the blind review workbook reviewed and summarised (section 7).

### A control: unrelated entries

A gain with the termbase can come from the right terms, or from having any glossary in the instructions.  A third
condition, `unrelated`, tells them apart:

> Translate C:\\Work\\guide.txt into German with Anthropic's claude-opus-5-6 and C:\\Work\\Company.ttb, five runs, with the
> conditions "without", "with" and "unrelated".

It has the instructions of `with` and as many entries for each segment, drawn at random from the same termbase, but none
that has to do with the segments of the same request.  An entry isn't drawn when its source term is in one of them, or
when one of its target terms is, or has inside it, a target term of an entry found there: "unvollständige Maschine"
would give away "Maschine".

- **Name all three conditions.**  The comparison needs them in one run, so an earlier run without `unrelated` can't be
  added to.  It costs about as much as `with`.
- **The same entries go in every run**, so that the runs differ by the model only.  The answer gives the number drawn and
  the draw's seed.
- **A small termbase may have too few.**  The answer then gives how many are missing, and refuses the run when there are
  none at all.  Fewer segments in a request leave more to draw from.  The printer guide is too small for this in batches
  of 10: every entry of Office.ttb that could be sent is in it.

`compare_runs` compares `unrelated` with `with`.  A clearly lower share means that the right terms make the difference.
To see whether a glossary of unrelated terms does harm by itself, ask for `without` as the baseline.

### The whole termbase in every request

The Lab picks the terms for each segment.  Someone who pastes a glossary into a chat sends all of it.  The condition
`whole` does the same, so you can see whether picking the terms makes a difference:

> Translate C:\\Work\\guide.txt into German with Anthropic's claude-opus-5-6 and C:\\Work\\Company.ttb, five runs, with the
> conditions "without", "with" and "whole".

Each request has every entry with a preferred target term once, before the segments, with all its source terms.  The
segments have no terms of their own, and the instructions are those of `with` but for where the terms are.

- **Use a termbase much larger than the text.**  The answer gives the number of entries sent, how many of them are in the
  text and how many aren't.  With few that aren't, the run can't show whether they get in the way.
- **The cost grows with the termbase.**  An entry took about 40 tokens in the experiment of December 2026, so 500 entries add about 20,000
  tokens to every request.  A termbase with more is refused before anything is sent, with the number of entries and
  requests.  To send it all the same, ask for a higher limit.  Larger batches need fewer requests.
- **A model on your own computer** may have room for a small glossary only.  Ollama takes about 4,000 tokens by default on a
  graphics card with less than 24 GB, for the terms, the segments and the reply together, and a longer request may be cut
  without a message.  Set `OLLAMA_CONTEXT_LENGTH` higher first.

`compare_runs` compares `whole` with `with`.  Look at the added terms too: they show whether the model uses terms of the
glossary where the source doesn't have them.  When no change is shown, that doesn't prove that the whole termbase does as
well: the interval by entry shows how much worse it could still be.

### Mistakes in the termbase

To find out how much harm wrong entries do, name one or more of the conditions `wrong10`, `wrong25` and `wrong50`:

> Translate C:\\Work\\guide.txt into German with Anthropic's claude-opus-5-6 and C:\\Work\\Company.ttb, five runs, with the
> conditions "without", "with" and "wrong25".

10%, 25% or 50% of the entries found in the text are sent with the target terms of another entry, as when two rows of a
glossary are mixed up.  The instructions are those of `with`, and the termbase file isn't changed.  The other entry is
never one found in the same segments, and neither of the two has a target term that is, or has inside it, one of the
other's.

- **Make five runs.**  Every run has another set of wrong entries, so more of them are tried.  In five runs at 10%, about
  half of the entries are wrong once; at 25% and 50%, all of them are wrong at least once.  An entry has the same wrong
  terms whenever it is wrong.
- **Name only the shares you need.**  Each costs about as much as `with`, and is one more comparison to correct for.  In
  every run, the entries wrong at 10% are also wrong at 25% and 50%.
- **Use a text with many terms.**  The answer gives how many entries are wrong in each run, and how many different ones
  over the runs.  A small text can't tell the shares apart: of the three entries in the printer guide, 10% and 25% are
  both one entry.
- **They are obvious mistakes.**  The term for something else is easier to notice than an outdated or a nearly right one,
  so a model may ignore more of them than it would in a real termbase.

`compare_runs` compares each of them with `with`.  To see whether a termbase with that many wrong entries is still better
than none, ask for `without` as the baseline.

### Leaving out the forbidden terms

`with` tells the model which terms not to use: the deprecated and superseded ones.  Naming a term may keep the model from
using it, or may suggest it.  The condition `noforbidden` shows which:

> Translate C:\\Work\\guide.txt into German with Anthropic's claude-opus-5-6 and C:\\Work\\Company.ttb, five runs, with the
> conditions "without", "with" and "noforbidden".

It is `with` without the forbidden terms and without the sentence that tells the model not to use them.  The preferred
and admitted terms are the same.

- **Use a termbase with forbidden terms.**  The answer gives how many of the entries in the text have one, and in how many
  places: a place is a segment and an entry found in it.  The run is refused when no entry in the text has one.  With
  fewer than six, the test by entry can't show a difference in how often they are used.
- **Expect little with a large model.**  In December 2026, gpt-5.5 used no forbidden term once it had the termbase, in
  2,530 places over five runs of three texts.  With such a model the run can only show whether leaving the terms out does
  harm.  A small local model still used one in 11 of 294 places, over three runs of one text.

`compare_runs` compares `noforbidden` with `with`.  When neither has a forbidden term, the model didn't need to be told
in this text.  That doesn't show that it never does.

### Sending definitions and notes

A word can have several senses: a "cover" is the lid of a printer or the first page of a booklet.  The condition
`definitions` shows whether the definitions and notes in the termbase help the model to choose:

> Translate C:\\Work\\guide.txt into German with Anthropic's claude-opus-5-6 and C:\\Work\\Company.ttb, five runs, with the
> conditions "without", "with" and "definitions".

It is `with`, and each entry also has its definition and its notes.  One more sentence in the instructions tells the model not
to use an entry's terms where the segment has the word in another sense.

- **The definitions and notes go to the service**, as they are in the termbase.  Notes can be internal comments, so look at
  yours before you start.
- **The fields** are those named Definition, and Note, Comment or Remark.  A field with another name, such as "Usage
  note", isn't sent.
- **One definition for each entry**: the source language's, otherwise the one of the whole entry, otherwise the target
  language's.  The notes are those of the entry, of the two languages and of the terms that are sent.
- **Use a text and a termbase with such words.**  The answer gives how many of the entries in the text have a definition or
  a note, and how many share a source term with another entry.  The run is refused when no entry has either.  With fewer
  than six, the test by entry can't show a difference.
- **The cost** grows with the length of the texts, as an entry's go with every segment it is in.  The answer gives how many
  characters they add to a run.

`compare_runs` compares `definitions` with `with`.  **The share of the preferred term can't show whether the sense is
right:**

- When the model leaves out an entry that doesn't fit, the share falls, and the translation can be better.
- When two entries share a source term, the check looks for both in each segment.  When the model takes the other one,
  one entry gains, one loses, and the share stays the same.  As only one of the two fits, the share can't reach 100%: in a
  short text about a printer, 56.3% was the most that was possible.

The short answer has a sentence in bold about each of these when it applies.  So look at the number of entries that
changed, and have the blind review done (section 7).  Its reviewer sees which sense is right.

### Examples of inflected terms

A termbase has each term in its dictionary form, and a sentence often needs another one: "Schalter" is "des Schalters" or
"den Schaltern".  The condition `inflected` shows whether a few examples change the forms the model uses:

> Translate C:\\Work\\guide.txt into German with Anthropic's claude-opus-5-6 and C:\\Work\\Company.ttb, five runs, with the
> conditions "without", "with" and "inflected".  The examples are in C:\\Work\\examples.txt.

It is `with`, and the instructions also have your examples.  Write them in a text file, with a blank line between them:

```
switch = Schalter
Check the position of the switch.
Prüfen Sie die Stellung des Schalters.

switch = Schalter
The labels are on the switches.
Die Beschriftungen befinden sich auf den Schaltern.

fan = Lüfter
The speed of the fan is too low.
Die Drehzahl des Lüfters ist zu niedrig.
```

- **Someone who knows the target language writes them.**  A mistake in them can get into the translations.  Don't let the
  Assistant write them.
- **Use terms that aren't in the text**, otherwise the run partly tests the examples themselves.  The answer names the entries
  of the text that are also in them.
- **They go to the service as they are**, with every request of this condition.  The file is plain text, saved as UTF-8, and has
  at most 4,000 characters.  You can write the examples in another way: only the blank lines between them count.
- **Expect little with a large model into German.**  In December 2026, gpt-5.5 used other forms than the termbase's about as often
  with the termbase as without it.  A smaller model, or a language with more forms, may change more.

`compare_runs` compares `inflected` with `with`.  A term in another form counts as used, so the share of the preferred term
can't show what the examples do.  Look at how often the term is in another form than the termbase's.  **It shows whether the
forms changed, not whether they are right.**  The blind review does (section 7): a wrong form is an error of grammar.

In a language whose inflected terms aren't recognised, such as Polish (section 13), that share can't be counted either.  Only
the blind review can then show a difference.

### Before and after a clean-up

Cleaning up a termbase takes time.  The condition `cleaned` shows whether it changes the translations, with the termbase
as it was and as it is now in one run:

> Translate C:\\Work\\guide.txt into German with Anthropic's claude-opus-5-6 and C:\\Work\\Company.ttb, five runs, with the
> conditions "without", "with" and "cleaned".  The cleaned termbase is C:\\Work\\Company cleaned.ttb.

`with` has the terms of the original termbase and `cleaned` those of the second one.  Nothing else differs, and it costs about as
much as `with`.

- **Copy the termbase file before you start**, then clean up the copy in vocabula.  Entries are matched by their number, and vocabula
  gives an entry a new number whenever it adds it to a termbase.  So a new termbase made from an export has other numbers.
  When at least half of the entries can't be the same ones, the run is refused; when it is fewer, the answer has a warning.
- **Cleaned entries in a file**, such as from Excel: import them into a copy of the termbase, and choose "Match entries with
  the same entry number".
- **Use a text with entries that you changed.**  The answer gives how many of the entries in the text differ: those changed,
  those only in the original and those only in the cleaned one.  An entry has changed when the model is sent something
  else for it.  A corrected definition or another order of the terms doesn't count.  One without a preferred term isn't
  sent, so an entry that lost its preferred term counts as only in the original.  The run is refused when no entry differs.  With fewer
  than six, the test by entry can't show a difference.

`compare_runs` compares `cleaned` with `with`, and checks both against the **cleaned** termbase, as that is the one you now take
to be right.  The figures against the original are beside them.  `with` against `without` is still checked against the
original, so `with` can have two different shares in one answer.  Each comparison names its termbase.

**Checking against the cleaned termbase favours `cleaned`** wherever you changed a target term, as `with` wasn't sent the new
one.  The share shows whether the model followed your changes.  It doesn't show whether the translation is better: the blind review
does (section 7).  Compare `run1-with.tmx` and `run1-cleaned.tmx` for it.

### Correcting only the segments that need it

With the termbase, the model translates every segment again, and often words it differently where no term needed it.  The
condition `repair` shows whether the terms can be put in with fewer changes:

> Translate C:\\Work\\guide.txt into German with Anthropic's claude-opus-5-6 and C:\\Work\\Company.ttb, five runs, with the
> conditions "without", "with" and "repair".

It takes the translation of `without` from the same run and checks it, as in section 4.  Each segment where an entry doesn't
have its preferred term goes to the model again, with its terms and that translation, to be corrected.  The other segments
stay as they are.

- **It needs `without` in the same run**, and a run that doesn't have it is refused.
- **An admitted term isn't enough**: such a segment is sent again too, as `with` is also told to prefer the preferred term.
- **Each segment is corrected once.**  The correction is kept, even if it still lacks the term or has lost another one, and
  the figures show how often that happens.
- **The number of segments isn't known before the run.**  The answer gives the most there can be.  In our tests in
  December 2026, gpt-5.5 left out a preferred term in 18% to 38% of the segments, and a small model in 80%.  With that many,
  `repair` can cost as much as `with`.
- **Expect few extra terms from a large model**, as it uses nearly all of them in `with`.  Look at how much of the text
  stays the same.
- **Don't use it for a language whose inflected terms aren't recognised**, such as Polish (section 13).  A right term in
  another form counts as missing there, so its segment is sent again for nothing.  The answer has a warning.

`compare_runs` compares `repair` with `with`.  You can name `without` as the baseline, but only the segments without a
preferred term get a second try, so some of the gain can be the model's own variation.  **Fewer changes aren't necessarily
better.**  The blind review shows which translation is (section 7), also whether the corrected sentences are still right.

### The figures over all the runs

> Compare all the runs of that translation run.

**The short answer** is in a frame of its own, as for two translations (section 7).  For each comparison it has the
preferred term's shares, the change and the result by entry, the forbidden terms, the terms the source doesn't have, the
figures of that condition and, with a reference, the reference's share and its added and extra terms.  A sentence in
bold under them is something the figures can't show.  The warnings and the path of the report come last.  For more, ask
the Assistant.

`compare_runs` compares the files of each run, two conditions at a time, and takes the runs together:

- **Over the runs**: each share of section 7 (preferred term, preferred or admitted, with a forbidden term,
  consistent and mixed entries) in both conditions, and the change: the mean, the lowest and highest run,
  and a 95% confidence interval.  When the change's interval includes 0, the runs don't show an effect.
- **By entry**: the change in the preferred term's share by entry, as in section 7, with the runs added together: an
  entry counts once, however many runs there are.
- **Each run**: its own figures, the pairs that gained and lost the preferred term in the second condition, and a sign test
  on them (McNemar's test).  A small p means the split is unlikely to be chance.  This test counts every pair as separate
  evidence, also the pairs of one entry, so its p is often much smaller than the one by entry.
- **Added and extra terms**: the terms the source doesn't have (section 7), in a run: the mean, and the lowest and highest
  run.  Then the places that only one of the two conditions has, beside those that only one of two runs of the same
  condition has: when the first figure isn't above the second, the difference can be the model's own variation.  The report
  lists every place with the number of runs of each condition that have it.  One in most of the runs with the termbase
  and none without it is the first to read.
- **Unrelated terms used**, in a run with that condition: how many of the entries sent to it have their preferred term in
  the translation, beside how many have in the other condition, which wasn't sent them.
- **Wrong entries**, in a run with one of those conditions: in how many of their places the translation has the right
  term and in how many the wrong one, beside the same for the other condition, and whether the share of the entries that
  weren't wrong changes.  A place can have both terms, or neither, such as a synonym.  An entry whose term is part of
  another entry's longer term can still get its right term from that one.  The places where a wrong entry still has its
  right term are listed, all of them in the report, with the form found: look at those first that have another form, as it
  can be another word.  In one run, "drucken" (to print) counted as "Drucker", and no wrong entry had its right term.
- **Entries that have a forbidden term**, in a run with `noforbidden`: in how many of their places the translation has that
  term and in how many the preferred one, in both conditions, and the change in the first by entry.  The figure over all
  the places ("With a forbidden term") also counts entries that have none, so a difference looks smaller there.  The test
  by entry is a test of its own, and isn't in the correction for several comparisons (below).  The places with a forbidden
  term are listed with the form found, all of them in the report.  A form can be another word here too.  When `with` has
  no forbidden term, the run can't show whether leaving them out helps, and the short answer and the figure's line both
  have a note about it.
- **Entries that have a definition or a note**, in a run with `definitions`: in how many of their places the translation has
  the preferred term, in both conditions, and the change by entry, with a test of its own.  A lower share isn't
  necessarily worse (see "Sending definitions and notes" above).
- **The forms of the preferred terms**, in a run with `inflected`: where both translations have the preferred term, how often
  it is in another form than the termbase's, in both conditions, and the change by entry, with a test of its own.  It doesn't
  show whether the forms are right (see "Examples of inflected terms" above).
- **The entries that differ between two termbases**, in a run with `cleaned`: in how many of their places the translation has
  the cleaned termbase's preferred term, in both conditions, and the change by entry, with a test of its own.  Then the
  shares against the original termbase, for all the entries and for those that differ, without a test.  An entry that is
  only in the original has figures only there (see "Before and after a clean-up" above).
- **The segments sent again**, in a run with `repair`: how many there were, and how many places were without their preferred
  term in `without`.  Then, for `with` and `repair`, how many of those places have it now, how many places lost theirs, how many
  segments have another text than in `without`, and how close the segments sent again stay to it.  That last figure is chrF
  (below), where 100 is the same text.
- **Beside the reference**, when you name a person's translation in the question: its shares beside the means over the
  runs, as in section 7.
- **Run to run**: how many segments two runs of the same condition translate differently, and how many term outcomes
  differ, beside the same figures between the two conditions.  When the conditions differ no more than two runs of the
  same condition do, the difference is the model's own variation.  Two runs with wrong entries also differ because each
  has another set of them.
- **Warnings**: a language whose inflected terms aren't recognised (section 13), a run that isn't finished, a model name
  that changed between runs, a termbase changed since the translations were made, a condition without the one it is
  compared with, runs left out and segments left untranslated.  With one run, the short answer has a warning about that too.

A run with more than two conditions has several comparisons: each condition with the one it is meant to be compared with,
so `with` against `without`, and all the others against `with`.  They come first, side by side.  The more comparisons
you make, the easier it is for one to have a small p by chance, so the test by entry of each is corrected for all of them (Holm's method): go by the
**corrected p**.  To compare all the conditions with one of them instead, name it as the baseline.  Decide that before you
look at the figures: the comparisons of a second report aren't counted in the first one's correction.  `cleaned` is compared only
with `with` and `without`: with any other condition, both the termbase and the method would differ.
`score_translations` (below) makes the same comparisons, and corrects its sign tests in the same way.  A run with the
termbase and without it has one comparison and nothing to correct.

The two intervals of the change answer different questions.  The one over the runs covers whether this model would do it
again on this text; the one by entry, whether other terms would show it too.  When the first leaves out 0 and the change
isn't shown by entry, the model does follow the termbase here, but perhaps for a few terms only: look at the largest
parts.

One run has no interval over the runs and nothing to compare it with, so make at least three; five or more give a
narrower interval.  More runs don't add entries: for those, use a text with more different terms.  The figures measure
terminology only.  For quality, have one run's blind review done, and choose the run before you look at the figures.

### Automatic scores against a reference

With a person's translation of the same source, the Lab can score every segment of every run, which the blind review
can't cover:

> Score that run against C:\\Work\\guide-reference.tmx.

The reference is a `.tmx`, an `.sdlxliff` or a Studio project with the same source segments.  It must be a person's
translation: one made by an LLM scores the translations of the same LLM too high.

- **chrF** (0 to 100) is how much of the text the translation and the reference share, letter by letter.  The Lab works
  it out itself.
- **COMET** is a language model's estimate of quality.  The Lab doesn't run it: it writes the text files COMET needs to
  a folder beside the report, with the report's name and `_comet`, and gives the command.  Run that where COMET
  is installed, then ask again and give the `comet.json` it made.  Note which COMET model you used, as the file doesn't
  name it.

The answer gives each file's scores, the difference by segment with a 95% interval and a sign test, and the scores over
the runs.  Above 0, the translation with the termbase is closer to the reference.  When the interval includes 0, the
scores don't show a difference.  Segments without a reference are left out and listed.

The scores measure closeness to one reference, not whether a translation is right.  When the reference uses the
termbase's terms, using them raises the score by itself.  The blind review remains the measure of quality.

To score two files of your own, name them in place of the run and give the languages as locales or codes (en-GB or en).
There is no termbase here, so a termbase's name for a language, such as English, isn't accepted.

### What is recorded

`run.json`, in the run's folder, records what was sent and what came back, so the experiment can be described and
repeated: the provider, the model asked for and **the model name each response gave**, the address, the settings, the
exact instructions of each condition, the entries drawn for `unrelated` and their seed, the terms sent for `whole`, the
wrong entries of each run and whose terms they were given, the entries whose forbidden terms `noforbidden` leaves out,
the definitions and notes sent for `definitions`, the examples sent for `inflected`, the second termbase of `cleaned` and
the entries that differ, the segments sent again for `repair` and the entries missing in them, the source's and termbase's SHA-256 (which show whether a file changed between
runs), the tokens used, the time taken and the segments that failed.  If the model name returned changes between runs,
the service changed models during the experiment.

If vocabula closes during a run, the run stops.  The files finished before that are complete and stay, and the status
shows that the run stopped with the server.

### Publishing the results

`run.json`, the reports and the workbooks have your text, your terms and your paths in them.  To publish an experiment
without those, ask for a results pack:

> Write a results pack for the run 20261223-190329_gpt-5.5, with the review in C:\\Examples\\vocabulaLab\\Review Anna.xlsx.

Name several runs for one pack, usually one for each text.  The filled-in blind review workbooks are optional, and so is
a person's translation of each run's source.  The pack is a new folder with these files:

| File | What it has |
|---|---|
| `Results.md` | Everything to read: the settings, the prompts, the figures, the review scores and how to read them. |
| `settings.json` | The settings, prompts, counts and checksums, for a program. |
| `figures.csv` | Each figure over the runs: its mean, lowest and highest run and 95% interval. |
| `runs.csv` | Each run by itself. |
| `tests.csv` | The tests by entry. |
| `entries.csv` | The change of each entry, by its number. |
| `reviews.csv`, `agreement.csv`, `review_errors.csv` | With reviews: the scores, how far the reviewers agree, and the errors by category and severity. |

The runs are called "Run set 1", "Run set 2" and so on, in the order you gave them, and the reviewers "Reviewer 1" and
"Reviewer 2".  In the CSV files, shares go from 0 to 1.

The pack **never** has the source or target text, terms, definitions, notes, examples, file names, paths, labels, error
messages, or a reviewer's name or notes.  You can't ask for them to be kept.  Some things are replaced:

- a language has its standard name, such as English (United Kingdom), and not the termbase's own name for it;
- an address of your own is "another server", and one on your computer is "this computer";
- a category or severity that you added to a review workbook is "Own category 1" or "Own severity 1".

Two things are for you to decide:

- **Your own instructions to the model** are left out, and the pack gives their length.  Ask for them if they name nothing
  confidential.
- **The model's name.**  A model trained for a client often has the client's name in it.  The standard OpenAI and Anthropic
  models are published by their name.  For any other, nothing is written until you give the name to publish: the model's
  own, or another one such as "a model trained on client data".

Read `Results.md` before you publish the pack.  Two things can still show something about your material: an entry's number is
the one in your termbase, and a checksum lets anyone who already has the same file confirm that you used it.  Then add what the
pack doesn't have: who the reviewers were, and any chrF or COMET scores.

The figures are worked out again when the pack is written.  If the termbase has changed since the run, they are against
the termbase as it is now, and the pack has a note of that.

## 9. Studio projects

Every mode of `check_document` takes a Studio project or package instead of a single file.  The Lab reads the
project's files in the target language without Studio and without unpacking the package, checks them together, and
gives totals for the project and figures for each file.  Files the project lists that aren't on this computer are
named and left out.  A Trados Cloud project keeps its files online: open it in Studio first.

> List my Studio projects.

The Assistant shows the projects from each installed Studio version's projects list, newest first, and you choose one.
To search a folder instead:

> List the Studio projects under D:\\Projects\\2026.

The check of what an editor did with the terms (section 7) takes projects and packages too.

## 10. A termbase against your texts

Use it to see which entries of a termbase your texts use, how often, which they never use, and which terms it lacks.  The
before check (section 3) starts from one document.  This starts from the termbase, and takes as many texts as you have.

> Check the termbase C:\\Work\\Termbases\\Products.ttb against the texts in C:\\Work\\Manuals, in English.

Name the termbase, the texts and one language.  Name a target language too when you want to know how often the translations
follow the entries (see below).

**The texts** can be files, folders and Trados Studio projects or packages, in any mix:

- A folder is read with its subfolders.  Files of other kinds, such as pictures, are counted and left alone.
- A bilingual file or a project is read on the side that is in your language, whether that is the source or the target.
- A document that is there twice is read once: as Manual.docx and as Manual.docx.sdlxliff, or in a project and beside it.
  The Lab takes two files for the same document when they have the same name and most of the same text.  Two Word files
  with the same name are both read.
- A file that can't be read, or has no text in the language, is named with the reason.  The check goes on without it.

**What comes back**, first as a short answer that the Lab writes itself:

- **Entries never found**, found once, 2 to 9 times, 10 to 99 times and 100 times or more.
- **What the entries never found have in common**: the share never found by the words in the entry's shortest term.  The
  report also has it by the number of terms, for entries whose terms all have a capital, a digit, or a bracket, slash or
  comma, and by part of speech, subject field and term type where the termbase has those fields.
- **Entries found only in another form** than the termbase's.
- **Terms never found or rare.**  Rare means at most 10 times in 4 million words, the limit in
  [Warburton's study of four companies' termbases](https://aclanthology.org/L14-1394/) (2014).  With fewer than 400,000
  words, a term found once is already above that limit, so the answer has only the terms never found.
- **Entries found only by a forbidden term**, and **the forbidden terms still in use**: how often, where first, and how
  often the texts have the entry's preferred term.
- **The most frequent entries.**
- **Terms not in the termbase** (see below).
- **Repeated segments**, and the files left out or not read.

It also writes an Excel workbook with a row for every entry: how often its terms are found, as the termbase has them and
in another form, in how many segments and texts, and where first.  Sort and filter it to find, for example, the entries
of one subject field that are never found.  The report doesn't list the entries never found, as there can be thousands.

**How to read it:**

- **An entry that isn't found isn't a bad entry.**  It can be rare or new, or be there to steer writers, and the texts can
  be too few or the wrong ones for it.  Don't delete entries because of this check alone.
- **The Lab can't tell a term from a word of the general language**, such as "measure" or "state".  Such words are usually
  among the most frequent entries, so look through those yourself.
- **Another form can be another word** with the same stem: "authority" counts as another form of "authorization".  So look
  at the entries found only in another form before you count them as used.
- **Every occurrence counts**, in repeated sentences too, as they are in the texts.
- **A term inside a longer one of the same entry** counts as the longer one: "printing ink" isn't also "ink".  In another
  entry, "ink" counts there too.

### How often the translations follow each entry

Use it to find the entries that your translators don't follow.  It can be the entry that needs changing, not the
translations.  Add the target language to the request:

> Check the termbase C:\\Work\\Termbases\\Products.ttb against the texts in C:\\Work\\Projects, in English, with German as the
> target language.  Which entries don't the translators follow?

The translations come from the `.sdlxliff` and `.tmx` files and the Studio projects and packages that are translated from
your language into the target language.  The other texts still count for how often the terms are used, and the report has
the reason for each one without translations.

**Which segments count**: those that are translated, approved or signed off in Studio, locked segments whatever their
status, and everything in a `.tmx` file.  Drafts and rejected segments are left out, and the answer has their number.

**What comes back**, after the figures above:

- **The share with the preferred term**, as the termbase has it or in another form, then the shares with an admitted term,
  with only a forbidden term and with none of them.  A place is a segment and an entry in it, so a segment with three
  entries is three places.
- **Entries to review**: those whose preferred term is in fewer than 50% of at least 5 translated segments, the lowest share
  first.  The report lists the first 50 with up to three segments each, and the workbook marks them all.
- **Entries that can't be checked**, as they have no preferred target term.

The workbook then has the figures of every entry, and the first segment without its preferred term.

**How to read it:**

- **A low share isn't proof against the entry.**  The translation can have a pronoun, a shorter form or a right synonym.
  Read the segments before you change anything.
- **The source term in another form** is a column in the report.  When its number is close to the number of segments, the
  text may have another word with the same stem: "marketing" is also found in "placed on the market".
- **The same source term as another entry** is a column too.  The text can mean the other entry, and then its
  translation is right although this one's share is low.
- **An admitted term in most of the segments** can mean that it should be the preferred one.
- **The after check** (section 4) counts drafts too, so its figures for a file with drafts are different.

### Terms the termbase lacks

Use it to find terms to add.  The check always lists them, so there is nothing to ask for:

> Check the termbase C:\\Work\\Termbases\\Products.ttb against the texts in C:\\Work\\Projects, in English, with German as the
> target language.  Which terms does the termbase lack?

These are words and sequences of up to five words that occur at least twice in your texts, all of them together, and that no
entry covers.  A term counts as covered when an entry has it in any form, so "paper trays" is covered by "paper tray".

**There are two lists**, each with the most frequent first: terms of one word, and terms of two or more.  The most frequent
single words are mostly ordinary ones, such as "following" or "apply", so start with the longer terms.  The answer has the
first of each list, the report 50 of each, and the workbook all of them on the sheet Missing terms.

**With a target language**, each term has up to three suggested translations.  They come from your own translations, from
the segments that count (see above), without an AI model.  The number beside one is how many of the term's translated
segments have it in their translation:

- "State aid": "ayudas estatales" in 1,301 of 1,366 is almost certainly right.
- "one": "países participantes" in 10 of 57 isn't a translation: the two are often in the same sentences, no more.
- A term in only one translated segment has no suggestion.

**How to read it:**

- **Nothing is judged.**  Terms are found by how often their words recur, and translations by how often both are in the
  same segments.  Some won't be terms and some suggestions will be wrong, so treat both as lists to consider, not to add.
- **Repeated sentences count each time.**  When your texts have the same sentence twice, parts of it recur too and are
  listed, such as "insert the new one".  They are mostly long and have few occurrences.
- **A term in capitals covers the ordinary word.**  With "AIDS" in the termbase, "aid" isn't listed.

**Terms that occur once** are left out, as many of them aren't terms.  Ask for them when you want them ("also list the
terms that occur once").  They have a sheet of their own in the workbook, Found once, with the segment and its translation.
They have at most three words and no suggested translations.  A term that occurs once in a full sentence can be missing
from them, as the Lab can't tell where the term starts and ends.

With a very large collection, of many millions of words, you can ask for the check without the missing terms.  They take the
most memory, as the Lab has to hold all the texts together to count them.

A termbase of 38,000 entries and texts of a million words take less than a minute.  The check calls no service.  The
Assistant's model sees the figures, terms and file names in the answer, not your texts.  The terms the termbase lacks and
their suggested translations are words from your texts, and it sees at most 30 of those terms.

## 11. Reports

Every check, comparison, summary and score writes a Markdown report to:

`%LOCALAPPDATA%\vocabulaLab\reports\`

Each name ends with the time it was written.  When two reports would have the same name, the second has `-2` after the
time, the third `-3`, and so on:

| Name starts with | What it is |
|---|---|
| the document's name | A before, after or target-only check.  The after check's review workbook has the same name and `.xlsx`. |
| `termbase_` | A termbase against your texts.  Its workbook with a row for every entry and every missing term has the same name and `.xlsx`. |
| `compare_` | A comparison of two translations.  Its blind review workbook has the same name and `.xlsx`. |
| `edits_` | What editors did with the terms.  Its workbook with every place that wasn't kept has the same name and `.xlsx`. |
| `key_` | The key to a termbase copy with planted errors.  The key for a program has the same name and `.json`. |
| `planted_` | Who accepted the planted errors.  Its workbook with a row for every place has the same name and `.xlsx`. |
| `sample_` | A sample of the term check's results: an Excel workbook, without a report. |
| `review_` | The summary of a review workbook or of a filled-in sample. |
| `combined_reviews_` | Several blind reviews together. |
| `plan_` | The plan of an experiment. |
| `runs_` | The figures over all the runs of a translation run. |
| `scores_` | Scores against a reference.  The folder with the same name and `_comet` holds the files for COMET. |

Translation runs go in a folder each under `runs`, named after the time and the model.  Results packs go in a folder each
under `packs`, named `results_pack_` and the time.  Paste the folder's path into
File Explorer's address bar to open it.  A Markdown file opens in any text editor, and reads better in one that
shows Markdown, such as Visual Studio Code.

The report has everything the Assistant's answer summarises, in full.  The start of the after report from the example:

```
Mode: after translation
Document: C:\Examples\vocabulaLab\Printer guide\Printer guide.sdlproj
Studio project: Printer guide (en-GB to de-DE); de-DE files read: 1.
Termbase: C:\Examples\vocabulaLab\Office.ttb
Source language: English (EN-GB)
Target language: German (DE-DE)
Segments read: 6; translated: 6; untranslated (left out): 0.
Translated segments with at least one termbase term: 6 (100.0%).
Entries used: 3 of 4; can't be checked (no preferred German (DE-DE) term): 0.
Entries in segments: used 4, inflected 1, admitted 0, not used 2.
```

For a Studio project, it goes on with a table of the files.  Then come every entry used with its outcome counts and the
target terms it was rendered by, the findings to review with their source and target text, the mixed entries, and the
readiness findings.

## 12. Reading the results

- **Matching is by words.**  Case, widths and dashes make no difference.  A term counts when its words are in the segment
  in order, whatever separates them (a space or a hyphen), or in another form by the language's stemmer.  "Netz-Kabel"
  isn't "Netzkabel": one is two words, the other one.  Some languages have no stemmer (section 13).
- **Accents count**: "Druckér" isn't "Drucker".  In German, a word that differs only by an umlaut can count as another
  form, such as "Drücker" for "Drucker".
- **A segment counts once per entry**, however often the term is in it.  Only the check of a termbase against your texts
  (section 10) counts every occurrence, and its figures on the translations count a segment once per entry too.
- **Not used is not an error.**  It means the term wasn't found.  A synonym, a pronoun or a rephrasing all give Not
  used.  A person decides, in the review workbook.
- **The check can be wrong.**  It compares words and doesn't understand them.  Section 5 shows how to measure how often
  it is wrong for a translation.
- **Inflected** is counted apart from Used, as it may or may not be acceptable in your style guide.
- **Statuses come from the termbase.**  The Lab reads each term's status field as vocabula's translation check does.
  Without a status field, the first target term is preferred and the others admitted.
- **Candidates aren't judged.**  The terms-not-in-the-termbase list is found by frequency.
- **Readiness findings** are about the termbase, not the document: they list what the entries used are missing.
- **A 95% confidence interval** is the range the true figure is likely to be in.  When the interval of a change
  includes 0, no effect was shown.  That isn't the same as showing there is none: more runs or more text give a
  narrower interval.
- **A sign test's p** is how likely a split at least that uneven would be if neither side were better.  Below 0.05,
  chance is an unlikely explanation.
- **By entry** (sections 7 and 8), go by the test and not by the interval: the test decides whether a change is shown,
  and the interval shows its size.
- **Added and extra terms** (sections 7 and 8) are places to look at, not errors.  Go by the change, and read the places.
- **A share above the reference's** (section 7) isn't necessarily better.  The reference shows what one person's
  translation has, not the most that is possible.
- **A blind review without each entry** (section 7) shows whether the result depends on one entry.  It doesn't show that
  the entry is right or wrong, or what several entries do together.
- **Each figure answers its own question.**  The term shares measure whether the termbase was followed, chrF and COMET how
  close a translation is to one reference, and the blind review whether the translation is better or worse.

## 13. Languages and regions

- A language can be given as the termbase names it (English), as a locale (EN-GB) or as a code (en).  A code works
  when only one of the termbase's languages has it.  Automatic scores (section 8) take only a locale or a code.
- A Studio project, package or `.sdlxliff` gives its own languages when you leave them out.  A project with more than
  one target language needs the target given, except before translation, where the target is optional.  Comparing two
  translations and checking what an editor did always need both languages.
- A file's languages match the termbase's by language, whatever the region: an en-GB document is checked against a
  termbase whose English is EN-US.  When the regions differ, a line in the answer and the report gives both, for example
  "Regions differ: the document is en-GB to de-DE; the termbase has EN-US and DE-DE.  Terms were matched by language."
- A language in another script is another language: a Traditional Chinese file (zh-TW) isn't checked against a termbase
  whose Chinese is Simplified (ZH-CN), nor Serbian in Latin script against Serbian in Cyrillic.  The check stops and
  names the termbase's languages.
- When the termbase has the file's own locale, that one is used.  When it has two of the language and neither is the
  file's (an en-AU file against EN-GB and EN-US), the check stops and names the termbase's languages: give the one to
  use.

### Languages whose inflected terms aren't recognised

The Lab recognises a term in another form, such as "Druckers" for "Drucker", in Danish, Dutch, English, Finnish, French,
German, Italian, Norwegian, Portuguese, Russian, Spanish and Swedish.

In other languages with inflected words, such as Polish or Czech, a term counts only in the form the termbase has.
"Wyłącz drukarkę." is right, and counts as not using "drukarka".  The answer and the report then have a warning:

- **As the target language**, correct terms count as not used and forbidden ones aren't found.  Don't go by the shares, and
  don't compare two translations by them: the one that inflects its terms can look worse.  Use the blind review
  (section 7).
- **As the source language**, a term in another form isn't found, so entries are missing.  A translation run doesn't send
  the model the terms of such a place.
- **When a termbase is checked against your texts**, an entry can look unused because the texts have it only in other forms.

There is no warning for Chinese, Japanese, Korean, Thai and Lao, whose terms are found anywhere in a segment, or for
Vietnamese and Khmer, whose words have no other forms.

In the languages listed first, the Lab can still miss a form whose stem changes, such as Finnish "tulostimen" for
"tulostin".  Section 5 shows how to measure how often the check is wrong.

### Terms in capitals

An abbreviation often has the letters of another word, such as "IT" and "it", or "AIDS" and "aid".  So a word of a term
that is all in capitals counts only where the text has the same capitals.  An ending in small letters can follow:
"LEDs" counts for "LED".  This holds in every check, and for the terms a translation run sends to the model.

- **A text that has the abbreviation in small letters**, such as "pdf" for "PDF", doesn't count.  Add that spelling to
  the entry as a term.
- **In a heading all in capitals**, the check can't tell the two apart: "HOW IT WORKS" counts for "IT".
- **Other terms count whatever the case**: "aid" counts where the text has "AIDS".  So do words with a digit, such as
  "SO2", words with capitals and small letters, such as "MistJet", and terms of several words all in capitals.
- **Some plurals aren't recognised**: in English, "PCs", "DVDs" and "NGOs" don't count for "PC", "DVD" and "NGO".

## 14. When something goes wrong

The Lab stops with a message that explains what to do.  The Assistant passes it on.

| What you see | What to do |
|---|---|
| There is no document (or termbase) at … | Check the path.  Give the full path, with the drive. |
| Only .ttb termbases can be checked | Open the `.sdltb` in vocabula and save it as `.ttb`. |
| The termbase has no language '…', or more than one matches it | Give the language as the termbase names it, or its locale.  The message lists the termbase's languages. |
| … is in another script | The termbase has the language only in another script, such as Simplified Chinese for a Traditional Chinese file.  Use a termbase with the file's script. |
| The language of the texts is needed | Checking a termbase takes one language.  Give it as the termbase names it. |
| There is no text in … to check | None of the files could be read, or none has text in that language.  The message gives the reason for the first five. |
| The termbase has no terms in … | The language is there, but no entry has a term in it.  Name another language, or another termbase. |
| The target language is the language of the texts | Give the language they are translated into, or leave the target language out. |
| No entry with a term in … has one in … | The termbase has nothing to check the translations with in that target language.  Name another one, or leave it out. |
| … needs the source (or target) language | Give it.  A `.txt`, Office file or TMX doesn't name its languages. |
| … has more than one target language | Name the target language to check. |
| … is … to …, not …, or has no … text | The languages asked for aren't the file's.  Give the languages the file has. |
| The document (or termbase) can't be read (or opened) | The file is damaged, open elsewhere, or isn't what its extension shows.  Open it in its own program to check. |
| The after mode reads translated segment pairs | Give an `.sdlxliff`, `.tmx` or Studio project, not a Word or text file. |
| … has no target text | The file isn't translated yet.  Use the before check, or give the translated file. |
| None of the project's files in that language is on this computer | A Trados Cloud project: open it in Studio so its files are downloaded. |
| There is no key in the environment variable … | Add the key to the server's Environment in vocabula (section 8), then switch the server off and on. |
| The service refused the key | The key is wrong or expired: replace it in the server's Environment. |
| The key isn't allowed to use this model or service | Give the key access in your account with the service, or name another model. |
| The service at … couldn't be reached | Check your connection and the address.  For Ollama, check that it is running. |
| The service is still limiting requests after retries | Wait, or check the limits on your account with the service, then translate again. |
| The service has no model '…' | Check the model's name as the service writes it, and for `openai_compatible` the address. |
| An OpenAI-compatible service needs its address | Give it, such as `http://localhost:11434/v1/` for Ollama. |
| The Anthropic API takes no temperature or seed | Ask again without them. |
| The condition 'whole' would send … entries | The termbase has more entries than the limit.  Ask for a higher one if the cost is right, use a smaller termbase, or leave the condition out. |
| There is no condition '…' | The message lists the conditions.  Ask again with one of those names. |
| There is no entry to draw for the condition 'unrelated' | Use a termbase with more entries or a smaller batch size, or leave the condition out. |
| No entry found in … has a deprecated or superseded target term | `noforbidden` would be the same as `with`.  Leave it out, or use a termbase that has such terms. |
| No entry found in … has a definition or a note | `definitions` would be the same as `with`.  Leave it out, or use a termbase that has them. |
| The condition 'inflected' needs examples of terms fitted into sentences | Give the full path of the text file with your examples (section 8). |
| There is no file with examples at …, or … isn't a plain text file in UTF-8, or … is too long | Check the path, save the file with the encoding UTF-8, and keep it to 4,000 characters. |
| The condition 'cleaned' needs a second termbase | Give the full path of the cleaned termbase too (section 8). |
| The second termbase is only used in the condition 'cleaned' | Name `cleaned` in the conditions beside `with`, or leave the second termbase out. |
| The two termbases are the same | Both paths have the same file, or a copy that wasn't changed.  Give the original one and the cleaned one. |
| The cleaned termbase … doesn't have both languages of the run | The message lists the languages it has.  Give a termbase with both. |
| … have no term in common, so the numbers aren't those of the same entries | The cleaned termbase was made anew, such as from an export.  Clean up a copy of the original file, or import the cleaned entries into one with "Match entries with the same entry number". |
| No entry found in … differs between the two termbases | `cleaned` would be the same as `with`.  Leave it out, or use a text with entries that you changed. |
| The condition 'repair' corrects the translation of 'without' in the same run | Name `without` too, and `with` to compare it with. |
| No entry can be made wrong for … | Every other entry is in the same segments, or its target terms are too close.  Use a termbase with more entries, or leave the condition out. |
| There is no run …, or no run.json in … | Give the run's ID or folder as the Assistant gave it.  If you don't have it, look in the `runs` folder (section 11). |
| There is no termbase at …, where the run had it (or the cleaned one) | The termbase has moved since the run.  Give its path now. |
| The run in … has no condition 'cleaned' | That run has one termbase.  Leave the cleaned one out. |
| The run in … has nothing to compare with '…' | `cleaned` is compared only with `with` and `without`.  Name another baseline, or none. |
| The run in … has one condition only | There is nothing to compare.  Translate again with `without` and `with`.  The files of `without` alone are for the plan. |
| The run in … has no condition '…' to compare the others with | The baseline isn't in that run.  The message lists the conditions it has. |
| No run in … has both of its files translated | The run stopped early, or its segments failed.  Ask how the run went, then translate again. |
| compare_translations compares two files, not Studio projects | Give the `.sdlxliff` or `.tmx` file of each translation. |
| … is given twice | The machine translation and each edited version have to be files of their own.  If you have only the edited file, the machine translation in it is gone: take it from a copy, or from the project before the editing. |
| The edited version '…' has no finished segment | All its segments are drafts, rejected or empty.  Confirm the edited ones in Studio, or leave the version out. |
| No segment of the edited version '…' has the source text of one in … | It is of another text.  Give versions made from that machine translation. |
| Give one label for each edited version | Give as many names as versions, each different, or none. |
| … is one of the translations compared | The reference has to be another file: a person's translation of the same source.  Or leave it out. |
| The reference can't be used | The reason follows: its path, its languages or its file type, or it has no translated text. |
| No segment that is in both translations is translated in … | The reference is of another text, or is split into segments differently.  Make it from the same source file. |
| No segment is translated in both files and in … | The reference is of another text, or is split into segments differently.  Make it from the same source file. |
| No score in … is for these translations and this reference | The COMET file is from other texts.  Run the command again on the files the Lab wrote, without changing them. |
| The workbook … isn't there, or isn't a review workbook | Give the full path of the `.xlsx` the Lab wrote. |
| … isn't a blind comparison workbook | Combining takes only the workbooks that a comparison wrote.  Summarise the others one at a time. |
| … has no segment fully classified | The workbook isn't filled in, or no segment has all its rows done.  Leave it out, or have it finished. |
| No segment is classified in all of … | The reviewers of one comparison have no finished segment in common.  Have one finished, or leave it out. |
| … name the same two translations but differ in segment … | A text was changed in one of the workbooks.  Copy that reviewer's choices into a copy of the original. |
| … have different severity weights | The weights on the Settings sheets differ.  Set the same ones in every workbook, then combine again. |
| … compares '…' with '…' and … compares '…' with '…' | The workbooks are of different conditions.  Combine those of the same two conditions, the same one first. |
| … compare the same two translations the other way round | One comparison had the translations in the other order.  Compare them again with the same one first. |
| Give either the person's list of wrong terms or the number of entries | Planting errors takes one of the two: your list, or a number of entries to draw. |
| There is already a file … and the copy never replaces one | Give another name for the copy. |
| The copy can't go in the Lab's reports folder | The key is there, and the two mustn't be handed out together.  Name another folder. |
| … uses … entries of the termbase, so an error can't be planted in … | Ask for fewer wrong entries, or use a longer text. |
| Only … of the … entries can take a term from another entry | Ask for fewer, use a termbase with more entries, or give a list of wrong terms. |
| No copy was written, as a line of … can't be used | The message names each line and what is wrong with it.  Correct the list and ask again. |
| There is no key at …, or … isn't a key that plant_errors wrote | Give the `.json` file whose name starts with `key_`, in the reports folder. |
| The termbase copy with the planted errors isn't at … | Give its path if you have moved it.  If it is gone, plant the same errors again with the seed or the list in the key. |
| … doesn't have the planted terms of the key | That is the original, another copy, or a copy that was changed.  Give the one that was written with this key. |
| The translation of … has no finished segment with a planted entry that can be checked | It is of another text, or its segments aren't confirmed.  Confirm them in Studio, or leave it out. |
| No pack was written, as a model's name can identify a client | Give the name to publish for that model: its own, or another one (section 8). |
| … isn't a review of one of the runs in this pack | The message names the two translations the workbook compares.  Give their run too, or leave the workbook out. |
| There are … runs and … references (or model names, or termbases) | Give one for each run, in the same order. |
| The … sheet has lost its list, or has no … column | The review workbook's layout was changed.  Copy the reviewer's choices into the workbook as the Lab wrote it. |
| There is nothing to sample | No translated segment has a source term whose entry can be checked.  Check that the termbase and the languages are the right ones. |
| Row … has the category (or severity, or answer) '…', which isn't in the Settings sheet's list | It was typed in.  Pick one from the list in that cell. |
| … use the workbook as sample_term_check wrote it | The sample's layout, numbers or hidden sheet were changed.  Copy the answers into the workbook as the Lab wrote it, or ask for the sample again with the same seed. |
| The Assistant gives up waiting | A large document can take longer than the Assistant waits.  Raise "Wait for answers" in the server's settings in vocabula. |
| The server doesn't start, or shows no tools | See the install guide, `Installing vocabulaLab.pdf`: the .NET 10 runtime, the exe's path, and Unblock. |

To report a problem, raise an issue in the repository and describe your files rather than attaching them.  Never
attach customer termbases or documents.

© multifarious
