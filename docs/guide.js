'use strict';
// Optional enhancements. The whole manual, including the examples, is in the HTML.
const byId = id => document.getElementById(id);
const chapters = Array.from(document.querySelectorAll('main > section'));
const links = Array.from(document.querySelectorAll('#contents a'));
const index = [];

for (const chapter of chapters) {
  const title = chapter.querySelector('h2');
  const list = document.createElement('div');
  list.className = 'contents';
  let entry, parent;
  for (const element of chapter.children) {
    if (element.matches('h2,h3,h4[id]')) {
      const subtopic = element.matches('h4');
      const heading = (subtopic ? parent + ' · ' : '') + element.textContent.trim();
      if (!subtopic) parent = heading;
      const id = element.id || chapter.id;
      if (element !== title && !subtopic) {
        const link = document.createElement('a');
        link.href = '#' + id;
        link.textContent = heading;
        list.append(link);
      }
      entry = { id, heading, body: '' };
      index.push(entry);
    } else if (entry && !element.hidden) {
      entry.body += ' ' + (element.innerText || element.textContent).replace(/\s+/g, ' ');
    }
  }
  title.after(list);
}

// Search the actual chapter text; no secondary index to update or load over a network.
const query = byId('query');
const results = byId('results');
const matches = byId('matches');
function search() {
  const term = query.value.trim().toLowerCase();
  results.hidden = !term;
  matches.replaceChildren();
  if (!term) return;
  const hits = index.filter(row => row.heading.toLowerCase().includes(term) || row.body.toLowerCase().includes(term));
  byId('count').textContent = hits.length === 0 ? 'No matching sections. Try a shorter phrase.' :
    `${hits.length} matching section${hits.length === 1 ? '' : 's'} · select one or press Esc`;
  for (const row of hits) {
    const link = document.createElement('a');
    link.href = '#' + row.id;
    link.textContent = row.heading;
    const start = Math.max(0, row.body.toLowerCase().indexOf(term) - 48);
    const text = document.createElement('small');
    text.textContent = (start ? '…' : '') + row.body.slice(start, start + 125) + (row.body.length > start + 125 ? '…' : '');
    link.append(text);
    matches.append(link);
  }
}
query.addEventListener('input', search);
query.addEventListener('focus', search);
query.addEventListener('click', search);
byId('lookup').addEventListener('keydown', event => {
  if (event.key === 'Escape') {
    event.preventDefault();
    query.focus();
    results.hidden = true;
  } else if (event.key === 'Enter' && event.target === query && !results.hidden) {
    matches.firstElementChild?.click();
  }
});
document.addEventListener('click', event => {
  if (!byId('lookup').contains(event.target) || event.target.closest('#matches a')) results.hidden = true;
});
document.addEventListener('focusin', event => {
  if (!byId('lookup').contains(event.target)) results.hidden = true;
});
byId('lookup').hidden = false;

let current;
function markChapter() {
  const y = window.innerHeight * 0.25;
  const chapter = chapters.filter(item => item.getBoundingClientRect().top <= y).pop() || chapters[0];
  if (current === chapter) return;
  current = chapter;
  for (const link of links) {
    if (link.hash === '#' + chapter.id) link.setAttribute('aria-current', 'location');
    else link.removeAttribute('aria-current');
  }
}
window.addEventListener('scroll', markChapter, { passive: true });
window.addEventListener('resize', markChapter);
markChapter();

// Isolated teaching example, not the simulation. Keep all displayed intermediate signs explicit.
const channel = byId('channel');
const squash = z => z / (1 + Math.abs(z));
const signed = n => (n > 0 ? '+' : n < 0 ? '−' : '') + Math.abs(n).toFixed(4);
function calculate() {
  const c1 = Number(channel.value);
  const n = squash(c1);
  const a1 = squash(-1 / 16 + n);
  const a6 = squash(-n);
  byId('input-value').value = signed(c1);
  byId('calc-n').textContent = `N1 = f(${signed(c1)}) = ${signed(n)}`;
  byId('calc-a1').textContent = `A1 = f(−0.0625 + (${signed(n)})) ≈ ${signed(a1)}`;
  byId('calc-a6').textContent = `A6 = f(${signed(-n)}) ≈ ${signed(a6)}`;
  byId('calc-choice').textContent = a1 >= a6 ? 'A1 wins · different from silence' : 'A6 wins · same as in silence';
}
channel.addEventListener('input', calculate);
for (const button of document.querySelectorAll('[data-c1]')) {
  button.addEventListener('click', () => {
    channel.value = button.dataset.c1;
    calculate();
  });
}
calculate();
byId('calculator').hidden = false;
