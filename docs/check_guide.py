"""Check the static field guide from a checkout. Standard library only, no network or writes."""

from html.parser import HTMLParser
from pathlib import Path
import re
from urllib.parse import unquote, urlsplit

DOCS = Path(__file__).resolve().parent
ROOT = DOCS.parent
GUIDE = DOCS / 'index.html'
VOID = set('area base br col embed hr img input link meta param source track wbr'.split())


class Guide(HTMLParser):
    def __init__(self):
        super().__init__()
        self.stack = []
        self.ids = set()
        self.refs = []
        self.chapters = []
        self.nav = []
        self.images = 0
        self.topics = 0

    def fail(self, reason):
        raise SystemExit(f'index.html:{self.getpos()[0]}: {reason}')

    def handle_starttag(self, tag, attrs):
        fields = dict(attrs)
        key = fields.get('id')
        if 'id' in fields:
            if not key or key in self.ids:
                self.fail(f'duplicate or empty id: {key}')
            self.ids.add(key)
        if tag in ('section', 'h3') and not key:
            self.fail(f'{tag} needs a permanent id')
        if tag == 'section':
            self.chapters.append('#' + key)
        if tag == 'h3':
            self.topics += 1
        if tag == 'img':
            self.images += 1
            if not fields.get('alt', '').strip() or not fields.get('src'):
                self.fail('image needs src and a description')
        if tag == 'a' and 'nav' in self.stack:
            self.nav.append(fields.get('href'))
        for name in ('href', 'src'):
            if name in fields:
                self.refs.append((GUIDE, fields[name], tag == 'a'))
        if tag not in VOID:
            self.stack.append(tag)

    def handle_endtag(self, tag):
        if not self.stack or self.stack.pop() != tag:
            self.fail(f'unmatched </{tag}>')


def main():
    guide = Guide()
    guide.feed(GUIDE.read_text(encoding='utf-8'))
    guide.close()
    if guide.stack or not guide.chapters or guide.nav != guide.chapters:
        raise SystemExit(f'Check open tags {guide.stack}, chapter order and navigation: {guide.nav} vs {guide.chapters}')
    css = DOCS / 'guide.css'
    for resource in re.findall(r'''url\(['"]?([^'"()]+)['"]?\)''', css.read_text(encoding='utf-8')):
        guide.refs.append((css, resource, False))
    for doc in (ROOT / 'README.md', ROOT / 'CONTRIBUTING.md', DOCS / 'GP8.md', DOCS / 'GP16.md'):
        for link in re.findall(r'\]\(([^)]+)\)', doc.read_text(encoding='utf-8')):
            guide.refs.append((doc, link, True))
    for source, link, allow_web in guide.refs:
        url = urlsplit(link)
        if allow_web and url.scheme == 'https':
            continue  # Further reading is optional. Do not fetch it.
        if not link or url.scheme or url.netloc or url.path.startswith('/'):
            raise SystemExit(f'{source.name}: not a local reference: {link}')
        target = (source.parent / unquote(url.path)).resolve() if url.path else source
        if not target.is_relative_to(ROOT) or not target.exists():
            raise SystemExit(f'{source.name}: missing or out of tree: {link}')
        if target == GUIDE and url.fragment and unquote(url.fragment) not in guide.ids:
            raise SystemExit(f'{source.name}: unknown guide anchor: {link}')
    print(f'OK: {len(guide.chapters)} chapters, {guide.topics} topics, {guide.images} images, '
          f'{len(guide.refs)} references inspected (external links not fetched).')


if __name__ == '__main__':
    main()
