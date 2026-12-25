# Does terminology improve an LLM's translation?

An experiment with vocabula, vocabulaLab and OpenAI's `gpt-5.5-2026-04-23`, 23 and 24 December 2026.

## 1. The result

**It did on one of three texts.  On the other two, no reliable difference in quality was shown, better or worse.**

Three specialist texts were translated from English into German, five times without a termbase and five times with one.
Reviewers who didn't know which translation was which then marked the errors.

| Text | Approved terms used, without → with | Quality in the blind review |
|---|---|---|
| Medical devices | 94.7% → 99.1% | No difference shown in either run reviewed |
| MiCA (crypto-assets) | 96.5% → 100.0% (from 90.3%, counted strictly: section 4) | No difference shown in the run that decides; better in the second run |
| Machinery | 81.7% → 98.9% | Better in both runs |

- **All three texts together**, the termbase reduced the errors: -0.24 penalty points a segment, 95% interval -0.41 to
  -0.08.  By the rule fixed before the first translation, that counts as an improvement.  The second run repeats it:
  -0.19 (-0.32 to -0.06).
- **That result depends on the Machinery text.**  Without it, neither run shows a difference.  Within Machinery, most of
  the gain comes from one distinction, between a guard and a protective device.
- **The gain is in the terminology itself.**  With the terminology errors left out, no difference is shown.  The
  sentences around the terms got neither reliably better nor reliably worse.
- **The model follows the terminology.**  This is the firmest finding: more approved terms in all 15 pairs of runs.

The experiment supports a narrower statement than "terminology improves translation": **terminology improves the
translation where the model would otherwise get a term wrong or mix two forms of it, and makes no measurable difference
where the model's own wording is already acceptable.**  It isn't proof for other models, languages or kinds of text,
and the reviewers were AI, not people (section 7).

## 2. How it was tested

The same model translated the same text with the same instructions.  The only difference was the terminology: with the
termbase, each segment came with the approved and prohibited terms for the source terms in it.

| | |
|---|---|
| Model | OpenAI `gpt-5.5-2026-04-23`, the only model name in the replies |
| Settings | The service's defaults: no temperature, seed or extra instructions; batches of 10 segments |
| Runs | Five for each text, each without and with the termbase: 30 translations, 2,350 segments, none failed |
| Tools | vocabula 0.1.7's Assistant and vocabulaLab, following `Docs\Help\Testing terminology with an LLM.md` |
| Cost | $12.61: $5.27 without the termbase and $7.34 with it, at $5 and $30 for a million input and output tokens |

The plan was written down before the first translation, with the checksums of all the files, and wasn't changed.  It
fixed the model, the texts, the terms, the runs to review, the measure that decides and the rule for the conclusion.

### The measures

1. **Term use**, over all runs: the share of terms translated with the approved term.
2. **Quality, the measure that decides**: a blind review of whole segments.  Errors are marked by MQM category and
   severity: neutral 0 points, minor 1, major 5, critical 25.
   - Run 1 of each text was reviewed twice, and the mean of the two reviews decides.
   - Run 2 was reviewed once, to see whether the result repeats.
   - A correct synonym of an approved term wasn't an error.
3. **Automatic scores**, over all runs: chrF and COMET (`wmt22-comet-da`) against the official German.  They support the
   review and don't decide, because the official German uses the approved terms itself.

The rule: when the 95% interval of the difference lies wholly below 0, the terminology improved the translation; wholly
above 0, it made it worse; when it includes 0, no difference is shown.

### The reviewers

The reviews were done by AI: nine fresh sessions of Claude Opus 5.6 (`claude-opus-5-6`), a different maker's model from
the one that translated.  Each saw only the English and the translations, called A and B at random for each segment, and
the review rules.  None was given the termbase, the official German, the key or the purpose.  Their records show that
each opened only the rules and its own text.

## 3. The material

| Text | Source | Segments | Words | Entries |
|---|---|---|---|---|
| Medical devices | Regulation (EU) 2017/745, Articles 83 to 89: watching devices after sale, reporting incidents | 75 | 3,036 | 46 |
| MiCA | Regulation (EU) 2023/1114, Articles 7 to 15: public offers of crypto-assets | 76 | 2,916 | 34 |
| Machinery | Regulation (EU) 2023/1230, Annex III, 1.3 to 1.4.3: mechanical hazards and guards | 84 | 1,418 | 31 |

These Regulations define their own terms, and the official German gives an approved translation for each.  The approved
terms in the termbases come from there.  The prohibited ones were added for the experiment and aren't from the law.

The official German itself uses the approved term in 98.5% (medical), 100% (MiCA) and 86% (Machinery) of places; with
the admitted term, Machinery reaches 96%.  The two new term lists were corrected once against the official German, before
any translation existed.

The texts are © European Union, from EUR-Lex.

## 4. Term use

Mean of five runs, with 95% intervals:

| Text | Without | With | Change, in points |
|---|---|---|---|
| Medical devices | 94.7% | 99.1% | +4.5 (+4.1 to +4.8) |
| MiCA | 96.5% | 100.0% | +3.5 (+1.2 to +5.7) |
| Machinery | 81.7% | 98.9% | +17.2 (+14.0 to +20.5) |

- The approved term was used more often in all 15 pairs of runs.
- Prohibited terms fell from 4.6% to 0% in Machinery and from 0.7% to 0% in MiCA.  The medical text had none.
- In Machinery, the share of entries translated consistently rose from 90.6% to 98.5%.
- The model already used most of the terms without being given them, so on the first two texts there was little left to
  improve.

**MiCA's share without the termbase is too high.**  The Lab counts an inflected form of an approved term as the term.
It also took "Kryptowert-Whitepaper" for an inflected "Kryptowerte-Whitepaper", which it isn't.  Counted strictly, MiCA
rises from 90.3% (85.2 to 95.4) to 100%, by 9.7 points (+4.6 to +14.8).  This was found after the results were known.
A search of the other two texts for hyphenated variants of this kind found none; other kinds weren't searched for.

### Added on 25 December 2026

The Lab has changed since the experiment.  These are its new figures for the same translations.  The figures above stay
as they were first reported.  MiCA is now counted strictly.

**Consistent and mixed entries**, mean of five runs, with 95% intervals.  An entry in two or more segments is consistent
when every segment has the same one approved or admitted term, and mixed when there are two or more, or one in some
segments and none in others:

| Text | Consistent, without → with | Change, in points | Mixed, without → with | Change, in points |
|---|---|---|---|---|
| Medical devices | 81.6% → 90.4% | +8.8 (+4.6 to +13.0) | 10.4% → 9.6% | -0.8 (-8.2 to +6.6) |
| MiCA | 82.0% → 100.0% | +18.0 (+12.4 to +23.6) | 15.0% → 0.0% | -15.0 (-21.2 to -8.8) |
| Machinery | 58.8% → 96.5% | +37.6 (+27.8 to +47.4) | 25.9% → 3.5% | -22.4 (-31.9 to -12.8) |

These can't be compared with the 90.6% and 98.5% above, which left out the segments where no approved term was found.
In the official German, 88.0% (medical), 100% (MiCA) and 82.4% (Machinery) of these entries are consistent.

**The change in the approved term's share by entry**, the five runs added together.  The intervals in the first table
cover whether this model would do it again on these texts.  A term in many segments is still one term, so these figures
count entries, and cover whether other terms would show the change too:

| Text | Change, in points | 95% interval by entry | Entries that changed | p | Largest parts, in points |
|---|---|---|---|---|---|
| Medical devices | +4.5 | +0.5 to +11.8 | 9 of 46 | 0.0352 | PSUR +2.2, trend reporting +1.2, benefit-risk determination +0.5 |
| MiCA | +9.7 | +0.9 to +23.1 | 8 of 29 | 0.0078 | crypto-asset white paper +6.2, asset-referenced token +2.0, funds +0.7 |
| Machinery | +17.2 | +7.8 to +29.8 | 14 of 27 | 0.0001 | protective device +4.9, guard +4.2, combined machinery +1.3 |

- The change is shown on all three texts (exact sign-flip test, p below 0.05).  The intervals are wider than those over
  the runs, so its size for other terms is much less certain.
- On the medical text and MiCA, a few terms make up most of it.
- One run is often too little to show it: p is below 0.05 in 6 of the 15 pairs of runs.
- The entries are those found in the text.  This is about term use only; the quality figures in section 5 are unchanged.

## 5. Quality

![The difference in penalty points per segment for each text and all three together, in run 1 and run 2, with 95% intervals. Only Machinery and the three texts together lie wholly below 0 in both runs.](images/review-difference.png)

| | Penalty without → with | Difference per segment (95% interval) | Segments better / worse / same |
|---|---|---|---|
| **Run 1, which decides** | | | |
| Medical devices | 21.0 → 18.0 | -0.04 (-0.28 to +0.19) | 7 / 8 / 60 |
| MiCA | 20.5 → 20.5 | 0.00 (-0.18 to +0.20) | 11 / 8 / 57 |
| Machinery | 66.5 → 12.0 | -0.65 (-1.03 to -0.28) | 20 / 3 / 61 |
| **All three** | **108.0 → 50.5** | **-0.24 (-0.41 to -0.08)** | **38 / 19 / 178** |
| **Run 2, the repeat** | | | |
| Medical devices | 15.0 → 21.0 | +0.08 (-0.07 to +0.27) | 8 / 9 / 58 |
| MiCA | 32.0 → 17.0 | -0.20 (-0.37 to -0.04) | 23 / 10 / 43 |
| Machinery | 43.0 → 8.0 | -0.42 (-0.74 to -0.14) | 10 / 3 / 71 |
| **All three** | **90.0 → 46.0** | **-0.19 (-0.32 to -0.06)** | **41 / 22 / 172** |

The sign test over all three texts gives p = 0.016 for run 1 and p = 0.023 for run 2.  No critical error was marked in
any translation.

### Where the errors changed

Penalty points over all three texts, without → with the termbase:

| Errors in | Run 1 | Run 2 |
|---|---|---|
| Terminology | 53.5 → 3.5 | 62 → 3 |
| Accuracy | 23 → 18 | 4 → 14 |
| Grammar, spelling, punctuation | 16.5 → 11 | 10 → 15 |
| Style | 15 → 18 | 14 → 14 |

Terminology errors nearly disappear in both runs.  With them left out, the difference is -0.03 a segment (-0.16 to
+0.09) in run 1 and +0.06 (-0.004 to +0.14) in run 2.  Both intervals include 0, the second only just, so a small cost
elsewhere in the sentence can't be ruled out.

### Examples

**Better with the termbase:**

| English | Without | With | Why it matters |
|---|---|---|---|
| protective devices (Machinery) | Schutzeinrichtungen | nichttrennende Schutzeinrichtungen | "Schutzeinrichtung" alone also covers guards, so the requirement's scope is blurred |
| right of withdrawal (MiCA) | Rücktrittsrecht | Widerrufsrecht | A different right in German law |
| benefit-risk determination (medical) | Nutzen-Risiko-Bestimmung | Nutzen-Risiko-Abwägung | A literal rendering in place of the established term |

**Worse with the termbase.**  The approved terms are right, and something else in the sentence went wrong:

| English | With the termbase | The fault |
|---|---|---|
| guards shall be incapable of remaining in place (Machinery) | müssen ... nicht in Position bleiben können | Can be read as "need not be able to stay" |
| admission to trading of crypto-assets (MiCA) | eine Zulassung zum Handel mit Kryptowerten | Reads as a licence to trade |
| shall include a risk assessment (medical) | umfasst gegebenenfalls eine Risikobewertung | Makes a duty conditional |

Faults of this second kind also occur without the termbase.  The review doesn't show that the terminology causes them.

## 6. How firm the result is

These checks were added after the results were known, to see what they depend on.  They don't replace the planned
measure.

| All three texts | Run 1 | Run 2 |
|---|---|---|
| As planned | -0.24 (-0.41 to -0.08) | -0.19 (-0.32 to -0.06) |
| Without Machinery | -0.02 (-0.17 to +0.13) | -0.06 (-0.17 to +0.07) |
| Without the medical text | -0.34 (-0.57 to -0.13) | -0.31 (-0.50 to -0.14) |
| Without MiCA | -0.36 (-0.59 to -0.14) | -0.18 (-0.37 to -0.01) |
| Without the errors about guard and protective device | -0.09 (-0.22 to +0.04) | -0.03 (-0.11 to +0.05) |

- **One distinction carries the overall result.**  Errors about guard and protective device make up 36 of the 66.5
  points in Machinery without the termbase in run 1, and 36 of 43 in run 2.  With it there are none.  The same error
  counts again in every segment it appears in, so the intervals are narrower than the evidence behind them.
- **MiCA's second run is about consistency, and depends on how that is marked.**  Without the termbase, run 2 mixed
  "Kryptowert-Whitepaper" (18 times) with "Kryptowerte-Whitepaper" (28 times), and the reviewer marked the first form as
  a minor error in each of the 13 segments that have it.  Run 1 used the first form almost throughout (45 of 46 times),
  and neither reviewer marked it.  For another variant, "vermögenswertreferenziert", the reviewer of run 2 chose minor;
  in run 1 one reviewer chose neutral and the other left it unmarked.  With the termbase, all five runs used only the approved forms.
- **The two reviewers of run 1 agree closely**: the same verdict on 72 of 75, 70 of 76 and 81 of 84 segments.  They are
  the same AI model, so this shows that its judgement is steady, not that it is right.

### The automatic scores

Mean of five runs, with the 95% interval of the change:

| Text | COMET, without → with | Change | chrF, without → with | Change |
|---|---|---|---|---|
| Medical devices | 0.9032 → 0.9081 | +0.0049 (+0.0013 to +0.0085) | 78.3 → 79.0 | +0.7 (-0.5 to +2.0) |
| MiCA | 0.8950 → 0.8993 | +0.0043 (+0.0010 to +0.0076) | 78.2 → 79.3 | +1.1 (+0.1 to +2.2) |
| Machinery | 0.8697 → 0.8702 | +0.0005 (-0.0063 to +0.0073) | 67.8 → 69.7 | +1.9 (+0.8 to +3.1) |

No mean falls, so nothing here points to harm.  The rises are small and favour the termbase by design.  COMET shows no
change on Machinery, the one text where the review found a clear gain: it hardly registers the difference between
"Schutzeinrichtung" and "nichttrennende Schutzeinrichtung".  An automatic score alone would have missed the most
important finding.

## 7. What it doesn't show

- **No person has reviewed the translations.**  An AI reviewer can miss errors or mark things a translator wouldn't.  A
  German-speaking translator should review at least run 1 of Machinery before the result is relied on.
- **The reviewers may know the official terms too.**  These are published laws, and the review rules named the text as an
  EU regulation.  A reviewer that knows the official wording may mark a departure from it as an error, which would
  favour the termbase.
- **The reviewers could have guessed the subject.**  Their sessions ran inside this project, whose instructions mention
  terminology research, and their prompts named a termbase among the files they mustn't open.  They were told that other
  project instructions didn't concern the job, and couldn't tell which translation was which except by its wording.
- **The texts are public.**  The model may have met them, with their translations, in its training.  That fits its high
  share of approved terms unaided, and may make the effect smaller than it would be on a company's own texts.
- **One model, one language pair, one kind of text.**  The intervals cover these segments, not other texts.
- **"No difference shown" isn't "no difference".**  With about 75 segments, only a clear effect shows.
- **Two of the five runs were reviewed.**  Term use and the scores cover all five.
- **The termbases weren't checked by a German speaker.**

One thing went differently from the plan's timetable: the computer slept for nearly ten hours during run 2 of the
medical text.  The run carried on when it woke, and no segment failed.

## 8. Beside the earlier results

**The same medical text with a small model** (qwen3, 8 billion parameters, three runs on this computer):

| | Approved terms, without → with | COMET, without → with |
|---|---|---|
| qwen3 8b | 43.4% → 93.1% | 0.8287 → 0.8801 (+0.0514) |
| gpt-5.5 | 94.7% → 99.1% | 0.9032 → 0.9081 (+0.0049) |

The small model gains about ten times as much on COMET.  It fits the main finding: the less a model knows by itself, the
more the termbase adds.  The small model's translations haven't had a blind review.

## 9. What it means in practice

- **Give the model the terms it gets wrong.**  Check a translation made without the termbase first
  (`check_document`, mode `after`).  Where the approved terms are already there, expect little from adding them.
- **Look for terms that a general word blurs**, such as guard and protective device.  That is where most of the gain was.
- **Use it to keep a long text consistent.**  The model works in batches and can change its wording between them; the
  termbase held it to one form.
- **Expect to pay a little more.**  The terms made the input about three times as long and the translation 39% dearer.
- **Still have the translation reviewed.**  Terminology removes terminology errors, not the others.

### What would settle more

1. **A German-speaking reviewer** for the same workbooks.  Unmarked copies are ready.
2. **A company's own terminology**: a text and terms that aren't public and that differ from what the model would choose.
   This is the most useful next test, because it is how termbases are used, and these three texts couldn't test it.
3. **More text with many different term problems**, so that no single distinction carries the result.

## 10. The record

| Text | Run | Cost |
|---|---|---|
| Medical devices | `20261223-231250_gpt-5.5-2026-04-23` | $4.19 |
| MiCA | `20261224-094354_gpt-5.5-2026-04-23` | $4.86 |
| Machinery | `20261224-094456_gpt-5.5-2026-04-23` | $3.56 |

- **The translations**, with the prompts, settings and checksums in each `run.json`:
  `%LOCALAPPDATA%\vocabulaLab\reports\runs\`.
- **The plan, term lists, review rules, workbooks, reviews, results and scripts**:
  `C:\Examples\vocabulaLab\OpenAI experiment\`, on the computer the experiment ran on.  They aren't in the repository.
- **The intervals.**  Term use and scores: Student's t over the five runs.  Reviews: bootstrap with 10,000 resamples of
  the segments within each text.  The figures for each review match the Lab's own `summarise_review`.
- **The cost** is worked out from the tokens in the run records and prices published by price trackers, not from
  OpenAI's bill.  A request cut off when the computer slept may have been billed too.  vocabula's Assistant used about
  $0.21 more to start the runs.

To repeat the experiment, follow `Docs\Help\Testing terminology with an LLM.md`.

© multifarious
