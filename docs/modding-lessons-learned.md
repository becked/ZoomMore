# Old World Modding Lessons Learned

## Critical: UTF-8 BOM Required for Text Files

Text files (`text-*-add.xml`) **must** have a UTF-8 BOM (byte order mark: `ef bb bf`) at the start of the file. Without the BOM, the game silently fails to load the text and events won't fire.

**Fix:** Add BOM to text files:
```bash
printf '\xef\xbb\xbf' > temp.xml && cat original.xml >> temp.xml && mv temp.xml original.xml
```

**Verify BOM exists:**
```bash
xxd yourfile.xml | head -1
# Should start with: efbb bf3c 3f78 6d6c
```

## File Naming Conventions

| File Type | Correct Name | Notes |
|-----------|--------------|-------|
| Text strings | `text-add.xml` | Needs UTF-8 BOM |
| Event stories | `eventStory-add.xml` | No BOM needed |
| Event bonuses | `bonus-event-add.xml` | No `encoding="utf-8"` in XML declaration |

## XML Format: Use New Syntax

Use the **new format** with aliases for reliability:

```xml
<Subjects>
    <Subject alias="leader">
        <Type>SUBJECT_LEADER_US</Type>
    </Subject>
</Subjects>
```

## Text String Format

Use `<en-US>` tag for English text, **not** `<English>`:

```xml
<Entry>
    <zType>TEXT_EXAMPLE</zType>
    <en-US>Your text here.</en-US>
</Entry>
```

## Debugging Tips

1. **Check logs:** `~/Library/Logs/OldWorld/Player.log`
2. **Verify mod loads:** Look for `[ModPath] Setting ModPath: .../YourMod/`
3. **No errors doesn't mean success:** The game silently ignores malformed XML
4. **Test incrementally:** Start with minimal changes, add complexity gradually
