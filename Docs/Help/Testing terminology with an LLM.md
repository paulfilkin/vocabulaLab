# Testing terminology with an LLM

This guide takes you through one experiment, from start to finish: does giving an LLM your approved terminology make
its translation better or worse?  You ask vocabula's Assistant for each step, and vocabulaLab does the work and
measures.  The help, `vocabulaLab Help.pdf`, explains each tool in detail.

## 1. The experiment

The same model translates the same text twice, with the same instructions.  The only difference is the terminology:

- **without** the termbase: the instructions only;
- **with** it: the same instructions and, for each segment, the approved terms for the source terms in it.

Any difference between the two is then the effect of the terminology, or chance.  The experiment is repeated so that
the two can be told apart.

It asks two questions, which need different measures, and adds a check over every run:

| Question | Measure | Who measures |
|---|---|---|
| Does the model use the approved terms when it is given them? | The share of terms translated with the preferred term | The Lab |
| Is the whole translation better or worse for it? | Errors by MQM category and severity, in a blind review | A person |
| Does every segment of every run point the same way? | chrF and COMET against a person's translation | The Lab, and COMET |

The first can improve while the second gets worse: a model told to use a term may bend the grammar of the sentence
around it.  Never draw a conclusion about quality from the first alone.

## 2. What you need

- vocabula with vocabulaLab connected (`Installing vocabulaLab.pdf`).  The server's status should read "Connected,
  16 tools".  With fewer, your copy is older than this guide, and some of the tools it uses are missing.
- A key for an LLM service: Anthropic, OpenAI, or a service that takes OpenAI's requests.  Put it in the server's
  Environment in vocabula, never in the chat (the help, section 8).
- Three files, described in section 3: a source text, a termbase and a reference translation.
- A reviewer: a professional translator into the target language who knows the subject.  It is best if the reviewer
  isn't the person who runs the experiment.

**Which model.**  Use the one you would use for real work, as the result holds for that model only.  A small model on
your own computer, through Ollama, costs nothing and is good for practising these steps, but its translation is weak
and shows little about a large one.

## 3. Prepare the material

### The source text

- One specialist text, or several on the same subject, of about 3,000 words or 75 segments and more.  With less, the
  intervals are too wide to show anything.
- Dense with terms: at least 100 places where a termbase term occurs.
- Many different terms, not a few that repeat.  The test by entry (step 4) needs at least six entries that change.
- One the model gets wrong without help.  General vocabulary shows no effect, because the model already knows it.
- A `.txt` or Word file, with one paragraph for each segment, or an `.sdlxliff`.  For several texts, make a Trados
  Studio project and give that: every file goes into the same runs.

Text that has been public for years, with its translation, may be in the model's training.  Then the model does well
without the termbase, and the effect comes out smaller than on your own texts.

### The termbase

- A vocabula `.ttb` with both languages and a status field.  Each entry needs a **preferred** target term.
- Add the terms you don't want as **deprecated** where the model is likely to use them.  They are sent to the model as
  terms not to use, and counted.
- Decide the terms before you see any translation.  Terms chosen from the model's mistakes make the effect larger
  than it is.

### The reference translation

- A person's translation of the same source, segment for segment, as a `.tmx`, an `.sdlxliff` or a Studio project.
- Never one made by an LLM: it scores translations of its own kind too high.
- Without one, leave out steps 2 and 7, and the reference in step 4.  The experiment still works.

### The example

The example is the EU's Medical Device Regulation, Regulation (EU) 2017/745, Articles 83 to 89, on watching devices
after they are sold and reporting serious incidents.  It suits the experiment: it is specialist text, the Regulation
defines its terms in both languages in Article 2, and the German is an official translation.

| File | What it is |
|---|---|
| `mdr-vigilance-en.txt` | The English text: 75 segments, 3,036 words, without the article and paragraph numbers |
| `mdr-vigilance-reference.tmx` | The official German, aligned with it |
| `MDR.ttb` | 46 entries, English and German, with the preferred German terms from the Regulation |

The deprecated terms in it, such as "Vorfall" for incident and "Gerät" for device, were added for the example and
don't come from the Regulation.  The files are in `C:\Examples\vocabulaLab\MDR vigilance\` on the computer the guide
was written on, not in the repository.  To make them yourself, copy the articles from both languages of the
Regulation on EUR-Lex (eur-lex.europa.eu, CELEX number 32017R0745), one paragraph to a line.  The text is © European
Union and can be reused with the source named.

## 4. Write the plan down first

Decide these before the first translation, and don't change them after seeing a result:

1. The service and the model, by its exact name.
2. The number of runs: **five**.  Three is the least that gives a useful interval.
3. Which run will be reviewed: run 1, for example.  Choosing after looking at the figures lets you pick the one you
   like.
4. The question that decides.  For quality, that is the difference in penalty in the blind review.

Leave the temperature out unless you have a reason to set it.  Don't give a seed: with the same seed, some services
repeat the same translation, and the runs no longer show how much the model varies.

## 5. Run the experiment

Each step gives what to ask the Assistant.  Use your own paths.

### Step 1: check the source against the termbase

> Check C:\\Examples\\vocabulaLab\\MDR vigilance\\mdr-vigilance-en.txt against C:\\Examples\\vocabulaLab\\MDR
> vigilance\\MDR.ttb before translation, from English to German.

Look at **the segments with a term** and the entries used.  In the example, 72 of the 75 segments have a term, and all 46 entries are used.  If few segments have a term,
choose another text or add entries.  Correct the termbase now: a change after step 3 spoils the comparison, and the
Lab warns you of it.

Then find out whether the experiment can show anything:

> Plan an experiment with that text and termbase, from English to German.

The test by entry (step 4) needs at least six entries that change.  The text and the termbase show whether there are six
that can be checked: the example has 46.  They don't show how many the model already gets right.  For that, translate the
text once with the model you want to test, only without the termbase, which costs about a tenth of five runs with both:

> Translate C:\\Examples\\vocabulaLab\\MDR vigilance\\mdr-vigilance-en.txt from English into German with Anthropic's
> claude-opus-5-6, one run, only the condition "without".  The termbase is C:\\Examples\\vocabulaLab\\MDR vigilance\\MDR.ttb.

When it is done, ask again:

> Plan the experiment again with run1-without.tmx in that run's folder as the translation made without the termbase.

| Entries with room to improve | What to do |
|---|---|
| 9 or more | Go on. |
| 6 to 8 | Go on if you accept that the result may not be shown.  At least six have to improve and none get worse. |
| 1 to 5 | One translation usually shows fewer entries than five runs have.  Make one or two more and give them together, or choose a text the model finds harder. |
| None | Choose another text or other terms. |

With a large model, `gpt-5.5-2026-04-23`, the example has 5 to 8 entries with room in a single run and 10 over five runs.

Don't count a translation used for planning as one of the experiment's runs: make all five new.  A text chosen because the
model did badly on it once looks a little better the next time, whatever you give the model.

### Step 2: check the reference

> Check C:\\Examples\\vocabulaLab\\MDR vigilance\\mdr-vigilance-reference.tmx against the same termbase after
> translation, from English to German.

This checks the person's translation.  Even a good one doesn't use every preferred term: a pronoun or a rephrasing
counts as not used.  In the example its share is 270 of 274, 98.5%, and 3 of the 25 entries in two or more segments are
mixed.  Step 4 sets these figures beside the model's.  They show what one person's translation has, not the most a model
can reach: a model given the terms can score higher (see the end of section 7).

Look at each term with a low share here.  Either the translator chose a shorter form or a pronoun, or the entry is
wrong for this text: then correct it or take it out.
This step found such a fault in the example: "Nutzer", listed as a deprecated term for user, was also found in
"Nutzen", benefit.

### Step 3: translate

> Translate C:\\Examples\\vocabulaLab\\MDR vigilance\\mdr-vigilance-en.txt from English into German with Anthropic's
> claude-opus-5-6, without and with C:\\Examples\\vocabulaLab\\MDR vigilance\\MDR.ttb, five runs.

vocabula asks before the Lab sends anything.  The Assistant answers with the run's ID and works in the background.
Ask now and then:

> How is that translation run going?

Keep vocabula open until it is done.  Three runs of the example used about
76,000 input and 38,000 output tokens; the terms make the input larger.  Five runs use two thirds more.  Multiply by your service's prices to see the cost before a large
run.

If segments fail, the status gives how many in each file, and `run.json` lists them.  A few do no harm, as they are left
out of both sides.  If many do, start again with smaller batches ("in batches of 5").

**Optional: a control.**  To show that a gain comes from the right terms and not from having any glossary in the
instructions, ask for a third condition in the same run:

> Translate C:\\Examples\\vocabulaLab\\MDR vigilance\\mdr-vigilance-en.txt from English into German with Anthropic's
> claude-opus-5-6 and C:\\Examples\\vocabulaLab\\MDR vigilance\\MDR.ttb, five runs, with the conditions "without", "with"
> and "unrelated".

`unrelated` sends each segment as many entries as `with` does, drawn at random from those that have nothing to do with the
segments around it.  Decide on it before step 1: it takes about three quarters more input tokens, and the second
comparison is corrected for, so the test by entry needs at least seven entries that change and not six.  Give the number
of comparisons when you ask for the plan: "for two comparisons".

**Optional: the whole glossary.**  To see whether it matters that the Lab picks the terms for each segment, name the
condition "whole" too.  It sends every entry of the termbase once with each request, as when you paste a glossary into a
chat, and is compared with `with`.  Use a termbase much larger than the text for this.  The example's isn't: all of its 46
entries are in the text, so none could get in the way.  The help has more on the cost and the limit (section 8, "The
whole termbase in every request").

**Optional: a termbase with mistakes.**  To see how much harm wrong entries do, name the condition "wrong10", "wrong25" or
"wrong50" too.  That share of the entries in the text is sent with another entry's target terms, a different set in each
run, and the termbase file isn't changed.  Make five runs: of the example's 46 entries, 5 are wrong in each run of
`wrong10`, and 25 different ones over five runs.  Each share costs about as much as `with` and is one more comparison.  With
all three there are four, so the test by entry needs at least eight entries that change.  The plan of step 1 counts the
entries that can improve; it doesn't show how many can get worse.  The help has more (section 8, "Mistakes in the
termbase").

**Optional: without the forbidden terms.**  To see whether the model has to be told which terms not to use, name the
condition "noforbidden" too.  It is `with` without the deprecated and superseded terms and the sentence about them.  Of the
example's 46 entries, 6 have such a term, in 98 of its 274 places, so the test by entry needs all six to change the same
way.  The help has more (section 8, "Leaving out the forbidden terms").

**Optional: with definitions and notes.**  To see whether they help the model to choose the right sense of a word, name the
condition "definitions" too.  It is `with`, and each entry also has its definition and notes, which go to the service as they
are.  It needs a termbase that has some, and a text with words that have several senses.  The example's termbase has none,
so the run would be refused.  The help has more (section 8, "Sending definitions and notes").

**Optional: with examples of inflected terms.**  To see whether a few examples change the forms the model gives the terms, name
the condition "inflected" too, and give the path of a text file with the examples.  It is `with`, and the instructions also have
those examples.  Someone who knows the target language writes them, with terms that aren't in the text.  It matters most in a
language with many forms.  The help has more, with an example of the file (section 8, "Examples of inflected terms").

**Optional: before and after a clean-up.**  To see whether cleaning up a termbase changes the translations, name the condition
"cleaned" too, and give the path of the cleaned termbase beside that of the original.  It is `with`, with the terms of the cleaned
one.  Copy the termbase file first and clean up the copy, as the entries are matched by their number.  The answer gives how many of the
entries in the text differ.  This is a second comparison, so the test by entry needs at least seven that change.  The help
has more (section 8, "Before and after a clean-up").

**Optional: correcting only the segments that need it.**  To see whether the terms can be put in with fewer changes to the
text, name the condition "repair" too.  It takes the translation of `without` from the same run and sends only the segments
that lack a preferred term again, with their terms and that translation.  In our runs of the example, that would have been
about 13 of the 75 segments with gpt-5.5, and 60 with a small model.  The help has more (section 8, "Correcting only the
segments that need it").

### Step 4: does the model use the terms?

If you will also review the translations, let someone else do this step, or do it after step 6.  Its figures can
influence a review.

> Compare all the runs of that translation run, with C:\\Examples\\vocabulaLab\\MDR vigilance\\mdr-vigilance-reference.tmx
> as the reference.

With vocabula 0.1.9 or later, a frame under the tool's step has the short answer, which the Lab writes itself: the main
figures of each comparison, what the run can't show, and the warnings.  Ask the Assistant for the rest, or open the report.

Read, in this order:

1. **The warnings.**  A changed model name or termbase means that the runs aren't comparable: start again.  A warning that
   inflected terms can't be recognised in the target language means that the shares can be too low: go by the blind review
   (the help, section 13).
2. **Preferred term, change.**  How many percentage points the termbase added, with the 95% confidence interval over the
   runs.  When the interval leaves out 0, the model's own variation is an unlikely explanation: it would do the same
   again on this text.
3. **By entry.**  The same change, counting each entry once instead of every segment it is in, so a few repeated terms
   can't make the result look surer than it is.  It covers whether other terms would show the change too.  Go by its
   one-sentence result: the change is shown, it isn't shown, or there are too few entries to tell.  The interval by
   entry shows the size of the change, and doesn't decide.  The largest parts are the entries most of the change comes
   from.
4. **Beside the reference.**  The person's translation, given the same check over the same segments.  A share close to it
   is as good as this measure can show.  A share above it isn't necessarily better: look at the entries for which the
   reference has no preferred term, and at what it has instead.
5. **Run to run.**  Two runs of the same condition differ too.  The share of term outcomes that differ between the
   conditions should be well above the share that differs between two runs of the same condition.
6. **With a forbidden term.**  This should fall.
7. **Added and extra terms.**  The approved terms in segments where the source doesn't have them, or has them less often.
   A clear rise with the termbase means that the model also puts its terms where they don't belong.  They are places to
   look at, not errors, and the person's translation has some too, so go by the change.  In the report, read the places
   that most runs with the termbase have and none without it.  In a text about machinery, a large model wrote
   "Befestigungsmittel", the term for "fixing system", for "fixed by systems" in three of five runs with the termbase and
   in none without it.
8. **Consistent and mixed entries.**  Of the entries in two or more segments, the share with the same preferred or
   admitted term throughout, and the share that changes: a text that uses "Produkt" in some segments and the deprecated
   "Gerät" or another wording in others is mixed.  A mixed entry isn't always an error, as the wording can be a pronoun.
   The reference's shares are beside them.
9. **Each run's sign test.**  This is McNemar's test in its exact form.  A p below 0.05 means that the pairs gained and
   lost in that run are unlikely to be chance.  It counts every pair as separate evidence, also the pairs of one entry,
   so rely on the result by entry when the two differ.

With the control of step 3 there are two comparisons.  Go by the corrected p of each.  "'unrelated' against 'with'" should
show a clear fall in the preferred term's share: then the right terms make the difference.  If the share hardly falls, the
gain doesn't come from the right terms.  The figure for the unrelated terms used shows how often the model wrote a term that has
nothing to do with the segment because it was told to.

"'whole' against 'with'" shows whether the model finds the right terms in a whole glossary by itself.  When no change is
shown, look at the interval by entry before you conclude that it does as well: it shows how much worse it could still be.
A rise in the added terms means that the glossary's other terms get into the translation.

"'wrong25' against 'with'" shows what the wrong entries cost.  Read three figures together: how often the wrong entries have
the right term, how often the wrong one, and whether the other entries change too.  Check the places listed with the right
term, as a form found there can be another word: "drucken" (to print) counts as "Drucker".  A model that uses the wrong term nearly
every time follows the termbase without question, so the termbase has to be right.  To see whether a termbase with
that many mistakes is still better than none, ask for the comparison again with `without` as the baseline.

"'noforbidden' against 'with'" shows what naming the forbidden terms does.  Go by the figures for the entries that have a
forbidden term.  A higher share with that term in `noforbidden` means that naming it helps; a lower one, that naming it
suggests it.  When neither has any, the terms made no difference here.  That is likely with a large model: in our tests gpt-5.5
used none once it had the termbase.

"'definitions' against 'with'" shows whether the definitions and notes change which terms the model uses, not whether it
chose the right sense.  A lower share can be right, as the model may leave out an entry that doesn't fit, and the share stays
the same when one of two entries for the same word takes the place of the other.  Look at how many entries changed, and
review the pair `with` and `definitions` in steps 5 and 6.

"'inflected' against 'with'" shows whether the examples change the forms of the terms.  Look at how often the preferred term is
in another form than the termbase's: the share of the preferred term itself counts every form.  Neither shows whether a form is
right, so review the pair `with` and `inflected` in steps 5 and 6.

"'cleaned' against 'with'" shows whether the model follows the changes of a clean-up.  It is checked against the cleaned termbase,
so it favours `cleaned` wherever a target term has changed: a higher share alone isn't a better translation.  Read the
share of the entries that differ, and the same share against the original termbase beside it.  Then review the pair `with`
and `cleaned` in steps 5 and 6: that shows whether the clean-up made the translations better.

"'repair' against 'with'" shows whether correcting a translation does as well as translating with the terms.  Read two things
together: how many of the places without their preferred term have it now, and how many segments have another text than in
`without`.  A large model can hardly do better on the first.  Fewer changed segments mean less to read again, not a better
translation, so review the pair `with` and `repair` in steps 5 and 6.

When the interval over the runs leaves out 0 and the change isn't shown by entry, the model follows the termbase on this
text, but the change may come from a few terms.  More runs don't help then; a text with more different terms does.

These figures come from a check that matches words, and it can be wrong.  To find out how often, ask for a sample of its
results on one of the run's files, and have someone who reads both languages judge it:

> Make a sample of the term check's results for run1-without.tmx in that run's folder, against the same termbase,
> English to German.

The help explains the answers and the figures (section 5).  The reviewer of step 6 shouldn't do this before the blind
review, as it shows them one of the translations.

### Step 5: make the review workbook

> Compare run1-without.tmx and run1-with.tmx in that run's folder against the same termbase, English to German.  Call
> them "without termbase" and "with termbase".

Use the run you chose in section 4.  The answer gives the path of an Excel workbook, in which each segment's two
translations are called A and B at random.  Send the reviewer **the workbook only**.  The answer has the figures of the
terms, which can influence a review, and the Markdown report beside the workbook names the translations.

### Step 6: the blind review

The reviewer fills in the Review sheet: for each row, up to three errors, each with its MQM category and severity, or
**Not an error**.  Agree these rules first:

- Judge each version on its own, as if it were the only one, against the source.
- Judge the whole segment: accuracy, grammar, spelling, style and terminology.
- A correct synonym of the preferred term isn't an error.  Step 4 already counts whether the approved term was used,
  and marking it again would count the same thing twice.  Mark a term as an error when it is wrong or misleading.
- Use the same severity for the same error in A and B.

A second reviewer makes the result stronger.  Copy the workbook before anyone fills it in, and give each reviewer a
copy.

When it is done:

> The review of that comparison's workbook is done.  Summarise it.

Read:

1. **The mean difference in penalty per segment**, with its 95% interval.  Below 0, the translation with the termbase
   has fewer or lighter errors.  When the interval includes 0, the review doesn't show a difference.
2. **Better, worse and the same**, and the sign test.
3. **The errors by dimension.**  The total can hide a gain in one and a loss in another.  Look for errors that moved
   from terminology to grammar.
4. **The difference without each entry.**  The Lab leaves out each termbase entry's segments in turn.  An entry stands
   out when fewer than 1 in 100 random sets of as many segments move the difference as far.  If one does, and the
   difference is much smaller without it, most of the gain comes from that entry: write it down with the result.

With more than one filled-in workbook, from another reviewer, another run or another text, ask for them together:

> Combine the reviews in these workbooks: …

Check the grouping in the answer first: which workbooks are reviewers of one comparison, and which are runs of one text.
The overall difference is read as above, and so are the figures without each entry, overall and for each text.  For two
reviewers, it also gives how often they agreed, and Cohen's kappa, which allows for chance.  When they disagree often,
look at those segments with them before you trust the result.  Don't combine a person's review with an AI model's in one
figure.

### Step 7: score every run

> Score that translation run against C:\\Examples\\vocabulaLab\\MDR vigilance\\mdr-vigilance-reference.tmx.

This gives chrF for every run.  It also writes the text files that COMET reads and gives the command to run on them.
COMET is a separate program that runs on Python (github.com/Unbabel/COMET) and downloads a model of a few gigabytes.
Run the command in the folder given, then:

> Score that run again with the comet.json in that folder.

Look at whether the difference by segment is above 0 and whether its interval leaves out 0.  Above 0, the translation
with the termbase is closer to the person's.

Don't take a rise in chrF as better quality.  The reference uses the same approved terms, so using them raises chrF
by itself.  COMET depends on it less.  A **fall** in either tells you more: something else in the segments got worse.

## 6. Draw the conclusion

| Term use (step 4) | Blind review (step 6) | Conclusion for this model, text and termbase |
|---|---|---|
| Rises | Fewer or lighter errors, interval below 0 | The terminology improves the translation. |
| Rises | Interval includes 0 | The model follows the terminology.  No effect on the overall quality was shown, better or worse. |
| Rises | More or heavier errors, interval above 0 | The terminology is followed at the cost of quality.  See which dimension got worse. |
| Doesn't rise | Any | The model ignores the terminology or already knew it.  See its share without the termbase. |

Then check the scores of step 7.  If they point the other way from the review, look at the segments where they differ
most before you trust either.

"No difference shown" isn't "no difference".  With 75 segments, only a clear effect shows.  For a small one, use more
text, and combine the reviews.

Write down with the result: the model's name as returned, the dates, the number of runs, the termbase's and the
source's SHA-256 (all in `run.json`), who reviewed, and the COMET model if you used one.

To publish the experiment when your text or termbase is confidential, ask for a results pack:

> Write a results pack for that run, with the filled-in review workbook.

It is a folder with the settings, the prompts, the figures and the review scores, without the texts, terms and names.
Read it before you publish it, and add who reviewed and the scores of step 7, which it doesn't have.  Section 8 of the
help, "Publishing the results", has the details.

### What it doesn't show

- **Other texts, languages and models.**  The intervals cover this model on this text; the one by entry also covers other
  terms like these.  Repeat the experiment on other texts before drawing a general conclusion.
- **Other ways of giving terminology.**  `with` sends each segment's own terms as they are in the termbase.  What the whole
  termbase, definitions and notes, examples of inflected terms or a second request do is shown only by a run with those
  conditions (step 3).
- **Mistakes that are hard to see.**  The wrong entries have the term for something else.  An outdated or a nearly right
  term is harder for a model to notice, and may do more harm.
- **A reviewer can guess.**  The workbook hides which translation is which, but it lists each segment's approved terms,
  so a reviewer may work out which version used them.
- **One entry, or a few.**  The figures without each entry show whether one entry carries the result.  Two that act
  together, such as two terms the model confuses, can each look harmless.  In the experiment in section 7, "protective
  device" stands out in the machinery text: without its 12 segments of 84, the difference falls from -0.53 to -0.16.
- **One review is of one run.**  The runs of the same condition differ, and one review doesn't measure by how much.
  Have a second run reviewed too, and combine the reviews.

## 7. A worked example

These are real figures from the example material, made on 23 December 2026 with a small model on one computer: qwen3
with 8 billion parameters, in Ollama, with its reasoning turned off, temperature 0.3 and batches of 5.  Three runs
took 22 minutes, and no segment failed.

**Term use (step 4)**, over three runs, with 95% confidence intervals:

| | Without the termbase | With it | Change |
|---|---|---|---|
| Preferred term | 43.4% (40.2 to 46.7) | 93.1% (91.3 to 94.9) | +49.6 points (+46.4 to +52.9) |
| With a forbidden term | 24.6% (22.7 to 26.5) | 1.3% (0.3 to 2.4) | -23.2 points (-26.2 to -20.3) |

| Compared | Pairs whose term outcome differs |
|---|---|
| Two runs without the termbase | 4.9% |
| Two runs with the termbase | 1.2% |
| Without and with, in the same run | 50.2% |

In run 1, 135 pairs gained the preferred term and none lost it (p < 0.0001).  The interval leaves out 0, and the two
conditions differ far more than two runs of the same one.  The model follows the terminology.  The person's translation
reaches 98.5%.

**By entry**, the change is shown too: 30 of the 46 entries changed, 29 of them for the better, with p < 0.0001.  The
interval is +26.9 to +73.5 points, about seven times as wide as the one over the runs.  The largest parts of the change
are "device" (+9.6 points), "incident" (+8.8) and "serious incident" (+7.7).

**chrF (step 7)**, by segment: +13.3 (+9.8 to +17.3); 62 segments better, 9 worse, 4 the same.  Part of that comes from
the terms alone, so it isn't evidence of better quality.  **COMET** (`wmt22-comet-da`), by segment: +0.0514 (+0.0365 to
+0.0687); 62 segments better, 9 worse, 4 the same.

**The blind review (step 6)** hasn't been done: it needs a person.  So this example shows that the model uses the
terms, and shows nothing about quality yet.  These segments from run 1 show why the review is needed:

| Source | Without the termbase | With it |
|---|---|---|
| Data gathered by the manufacturer's post-market surveillance system shall in particular be used: | Die vom Hersteller nachverkaufssystem gesammelten Daten sollen insbesondere verwendet werden: | Die von dem Herstellers System zur Überwachung nach dem Inverkehrbringen gesammelten Daten sollen insbesondere verwendet werden: |
| for the identification of options to improve the usability, performance and safety of the device; | um die Optionen zur Verbesserung der Bedienbarkeit, Leistung und Sicherheit des Geräts zu identifizieren; | zur Identifizierung von Optionen zur Verbesserung der Gebrauchstauglichkeit, Leistung und Sicherheit des Produkts; |
| Post-market surveillance system of the manufacturer | Nachverkaufssystem des Herstellers | Überwachung nach dem Inverkehrbringen des Herstellers |

In the first, the approved term is right with the termbase, but "von dem Herstellers System" is wrong German.  In the
second, both terms are now the Regulation's.  In the third, the term is right and the word for "system" is gone.  The
term figures count all three as improvements.

### The same text with a large model

The experiment was then run in full with OpenAI's `gpt-5.5-2026-04-23`: this text and two other EU regulations, five
runs each, with a blind review by AI reviewers.  On this text the model already used 94.7% of the preferred terms
without the termbase, and 99.1% with it.  The review showed no difference in quality.  On a text about machinery, where
the share rose from 81.7% to 98.9%, the review found clearly fewer errors with the termbase.

With the termbase, both shares are above the official German's, which has 98.5% in this text and 86.1% in the machinery
text.  In the machinery text the official German has no preferred term in 21 places.  In 15 of them it has the shorter
"Schutzeinrichtung", which the termbase admits.  Over the five runs, the model has the full term in 101 of the 105
(21 places in five runs).  That follows the termbase more closely than the translator did, but doesn't show that the
German is better.  In this text the difference is one or two places in a run, too few to mean anything.

So check the share without the termbase first (step 1): when it is already high, there is little left for the
terminology to improve.

## 8. When something goes wrong

| What you see | What to do |
|---|---|
| The server shows fewer than 16 tools | Install the newest release of the Lab. |
| Many segments fail, or replies are cut off | Ask for smaller batches.  With Ollama, the default context is small: set the environment variable `OLLAMA_CONTEXT_LENGTH` to 8192 or more and start Ollama again. |
| A model on your own computer takes minutes for each batch | It may be a model that reasons before it answers.  Use one that doesn't, or turn reasoning off in the model. |
| "More than one model name" | The service changed the model during the run.  Name a dated version of the model if the service has one, and start again. |
| Every run gives the same translation | A seed, or a temperature of 0.  Leave both out. |
| The effect is close to 0 and the share without the termbase is high | The model already knows these terms.  Choose a text and terms it gets wrong. |
| Segments without a reference | The reference's source text differs from the source.  Make both from the same file. |

The help, section 14, has the other messages.

© multifarious
