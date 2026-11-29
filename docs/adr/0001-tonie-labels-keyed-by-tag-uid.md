# Personal labels are keyed by Tag UID and live in their own file

A Personal label (name, image, notes) belongs to the physical Tag, so we key it by the Tag's UID and store the audio hash only to tell which content the label was made for. A label therefore survives re-encoding a Tag and moves with a Tonie that is moved to another Tag. Copies of the same content on two Tags get separate labels.

Labels live in a new `tonieLabels.json`, with images copied into `customImages/` as 256 px PNGs. The existing hash-keyed `customTonies.json` is only read, to migrate names when a file with a matching hash shows up, and is never written. That way the WinForms TeddyBench, which reads that file as `hash -> name` and silently empties it when it can't parse it, keeps working with its old names.

## Considered Options

- **Keep keying by audio hash** (the old format): re-encoding a Tag, e.g. after changing the Track order, would lose its name and image.
- **Change the values in `customTonies.json` to objects**: one file, but it breaks the WinForms reader, which would then overwrite the file and wipe every name.
