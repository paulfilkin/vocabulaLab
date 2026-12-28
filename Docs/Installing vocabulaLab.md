# Installing vocabulaLab

vocabulaLab runs inside vocabula: the Assistant starts it and calls its tools when you ask it to check a document or a
translation against a termbase.  This guide installs a release and connects it.

## 1. What you need

- Windows x64.
- The latest version of vocabula.  If you already have vocabula, update it first.
- The .NET 10 Runtime for Windows x64.  The .NET Desktop Runtime 10 includes it.  If you aren't sure, install it from
  Microsoft's .NET download page; installing it again does no harm.
- Access to the vocabulaLab repository on GitHub.  The repository's owner sends the invitation; accept it from the
  email or from github.com/notifications.
- Only to translate with an LLM: a key for Anthropic, OpenAI or a service that takes OpenAI's requests, or a model on
  your own computer, for example in Ollama.

## 2. Download and unpack

1. Open the repository's Releases page: https://github.com/paulfilkin/vocabulaLab/releases
2. Under the newest release, download `vocabulaLab-v<version>.zip`.
3. Right-click the zip, choose Properties, tick Unblock and choose OK.  Windows marks files from the internet, and
   without this vocabula may not be able to start the server.
4. Unpack it to a folder of your own, for example `%LOCALAPPDATA%\Programs\vocabulaLab`.  Keep the files together:
   `VocabulaLab.exe` needs `e_sqlite3.dll` beside it.  The zip also has this guide, `vocabulaLab Help.pdf` and
   `Testing terminology with an LLM.pdf`.

If there is no Unblock box in Properties, the zip isn't marked and there is nothing to do.

## 3. Add it to vocabula

1. In vocabula, open Settings › Assistant › MCP servers and choose Add.
2. Name: `vocabulaLab`.
3. Connects by: A command on this computer (stdio).
4. Command: the full path of `VocabulaLab.exe`, for example
   `C:\Users\<you>\AppData\Local\Programs\vocabulaLab\VocabulaLab.exe`.
5. Leave Arguments and Start in folder empty.  Leave Environment empty unless you want the Lab to translate with an
   LLM: then add the key for the service, one line each, `ANTHROPIC_API_KEY=` and the key, or `OPENAI_API_KEY=` and
   the key.  vocabula keeps the values encrypted.  You can add a key later; switch the server off and on after.
6. Make sure "On: connect and offer its tools" is ticked, and save.

The server's status should read "Connected, 16 tools".

## 4. Check it works

Ask the Assistant, with your own paths:

> Check C:\Work\Manual.docx against C:\Work\Termbases\Products.ttb before translation, from English to German.

The Assistant answers with the headline figures and the path of the full report.  Give full paths to the document
and the termbase; the Assistant asks for them when you leave them out.

The other checks, in your own words:

- **A Trados Studio project**: give its `.sdlproj`, or a project or return package (`.sdlppx`, `.sdlrpx`), instead of
  a document, before translation, after it or for target only.  Ask the Assistant to list your Studio projects if you
  don't have the path to hand.
- **After translation**: a translated `.sdlxliff` or `.tmx`, with the source and target languages.  This also writes
  an Excel review workbook.
- **Target only**: a translation without its source, with its language.
- **A termbase against your texts**: which entries your files, folders and Studio projects use in one language, and which
  they never use.  This also writes an Excel workbook with a row for every entry.
- **Compare two translations** of the same source, for example without and with the termbase.  This also writes a blind
  review workbook, in which the reviewer can't see which translation is which.  Give a person's translation as the
  reference to set its figures beside them.
- **Measure the term check itself**: a random sample of its results in an Excel workbook, for a person to judge.
- **Summarise a review**: any of these workbooks, after a person has filled it in.  For the two reviews, ask for a pass
  threshold, such as 99, if you want pass or fail.  For the sample, you get how often the check is wrong.
- **Combine several blind reviews**, from more than one reviewer, run or text: the difference over all of them, and how
  far the reviewers agree.
- **Plan an experiment**: whether a text has enough terms that can improve to show an effect, before you pay for a
  translation.
- **Translate with an LLM**, without and with the termbase, for an experiment: name the service and the model.  The help
  has other conditions you can name, such as the whole termbase or unrelated terms as a control (section 8).  This needs
  a key in the server's Environment (section 3), sends the source text and the terms for it to that service and costs
  money.  It runs in the background; ask the Assistant how it is going.
- **Compare all the runs** of a translation run: the termbase's effect over the runs, and how much the model varies by
  itself.  This takes a reference too.
- **Score translations** against a person's translation of the same source: a whole translation run, or two files.
- **Write a termbase copy with planted errors**, for a study or a course on whether people notice wrong entries, with a key
  for you.
- **Check who accepted the planted errors** when the participants' translations are back.

Termbases must be vocabula `.ttb` files.  Save an `.sdltb` as `.ttb` in vocabula first.  The Lab never
changes them: planting errors writes a new file.

Never type a key into the chat: the Lab reads it from the server's Environment only.

A large document can take longer than the Assistant waits.  If it gives up, raise "Wait for answers" in the server's
settings.

`vocabulaLab Help.pdf`, in the zip beside the exe, explains each check, what to ask and how to read the results, with
examples.  `Testing terminology with an LLM.pdf` takes you through a whole experiment: whether giving an LLM your
terminology improves its translation.

## 5. Where the results go

Reports (Markdown) and review workbooks (Excel) go to `%LOCALAPPDATA%\vocabulaLab\reports\`, named after what they
are and the time (section 11 of the help).  Translation runs go in `runs\` under it, a folder for each.  Paste that path
into File Explorer's address bar to open the folder.

## 6. Updating

1. In vocabula, switch the server off: untick "On" in its settings.
2. Download the new release, unblock it as in section 2, and unpack it over the old files.
3. Tick "On" again.  The status should read "Connected, 16 tools".  Fewer means that vocabula still starts an older
   copy: check the path in Command.

Your settings, keys and earlier reports stay as they are.  The PDFs in the zip belong to the release they came with, so
read the new ones.

## 7. Reporting a problem

Raise an issue in the repository with the Bug or Feature form: what you asked, what you expected and what happened.
Describe your files rather than attaching them, and never attach customer termbases or documents.  A report from
`%LOCALAPPDATA%\vocabulaLab\reports\` helps when it holds no customer text.
