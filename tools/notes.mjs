// The lines of a version's entry in WhatsNew.json, in the sections Mira shows them in (WhatsNew.cs, ReleaseHighlights.Sections):
// what is new, then better, then fixed ("kind" of each line), an empty section left out. Used by the Discord
// announcement, winget's release notes and the AltStore source.
const titles = {
  en: { new: 'New', improved: 'Improved', fixed: 'Fixed' },
  fr: { new: 'Nouveau', improved: 'Amélioré', fixed: 'Corrigé' },
};

/** [{ title, lines }]: a single one without a title when a line has no kind (the versions before the sections). */
export function sections(changes, language = 'en') {
  const names = titles[language];
  if (changes.some((change) => !Object.hasOwn(names, change.kind ?? ''))) return [{ title: null, lines: changes }];
  return Object.entries(names)
    .map(([kind, title]) => ({ title, lines: changes.filter((change) => change.kind === kind) }))
    .filter((section) => section.lines.length);
}

/** The same as text: each title as `heading` writes it, a line per change as `line` does, a blank line between sections. */
export function sectionText(changes, { language = 'en', heading = (title) => title, line }) {
  return sections(changes, language)
    .map((section) => [...(section.title ? [heading(section.title)] : []), ...section.lines.map(line)].join('\n'))
    .join('\n\n');
}
