# PowerLeitstand PRO · Rust Test-Beta

Die portable Windows-x64-EXE öffnet eine native, lesende Ansicht geplanter Aufgaben. Sie zeigt Aufgabenname, Status und nächsten Lauf. **Neu laden** liest die Aufgaben erneut. Windows entscheidet, welche Einträge für den angemeldeten Benutzer lesbar sind.

Die Vorschau speichert keine Benutzereinstellungen und führt keine Aufgaben aus. Sie lässt sich neben der WPF-Version starten. Der WPF-Updater berücksichtigt den separaten Rust-Tag nicht.

Build auf Windows mit Rust und passender Windows-Toolchain: `cargo build --release --locked`. Die Abfrage nutzt das mit Windows gelieferte `schtasks.exe`.

## English

The portable Windows x64 executable provides a native, read-only view of scheduled tasks with task name, status and next run. **Neu laden** refreshes the list. The preview runs alongside the WPF edition and uses the Windows-provided `schtasks.exe`.
