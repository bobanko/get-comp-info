// Suggestions under a form field that find what is typed in any alphabet (search-logic.js: suggestionsFor):
// «монитор» and «monitor» offer «Монітор». A native <datalist> finds only the exact text, so people typed
// a second spelling of a type that already existed.
// The list is fixed to the page, not inside the field's parent: tables scroll and would cut it off.
import { h, replace } from './dom.js';
import { marked } from './list-toolbar.js';
import { queryWords, suggestionsFor } from './search-logic.js';

const LIMIT = 12;
let lists = 0;

// options: () => the texts to offer, the most used first; read every time the list opens.
export function suggest(input, options) {
  const id = `suggest-${++lists}`;
  const list = h('ul', { class: 'suggest', id, role: 'listbox' });
  let shown = [];
  let active = -1;
  let picking = false;
  input.setAttribute('role', 'combobox');
  input.setAttribute('aria-autocomplete', 'list');
  input.setAttribute('aria-controls', id);
  input.setAttribute('aria-expanded', 'false');
  input.autocomplete = 'off';

  const isOpen = () => list.isConnected;

  const place = () => {
    if (!input.isConnected) return close();
    const box = input.getBoundingClientRect();
    list.style.left = `${Math.max(8, box.left)}px`;
    list.style.top = `${box.bottom + 2}px`;
    list.style.minWidth = `${box.width}px`;
  };

  function close() {
    if (!isOpen()) return;
    list.remove();
    active = -1;
    input.setAttribute('aria-expanded', 'false');
    input.removeAttribute('aria-activedescendant');
    window.removeEventListener('scroll', place, true);
    window.removeEventListener('resize', place);
  }

  const open = () => {
    shown = suggestionsFor(options(), input.value).slice(0, LIMIT);
    if (shown.length === 0) return close();
    const words = queryWords(input.value);
    active = -1;
    input.removeAttribute('aria-activedescendant');
    replace(
      list,
      shown.map((option, index) =>
        h(
          'li',
          {
            id: `${id}-${index}`,
            role: 'option',
            class: 'suggest-option',
            // mousedown, not click: the field keeps the focus and does not close the list first.
            onmousedown: (event) => {
              event.preventDefault();
              pick(index);
            },
          },
          marked(option, words),
        ),
      ),
    );
    if (!isOpen()) {
      document.body.append(list);
      input.setAttribute('aria-expanded', 'true');
      window.addEventListener('scroll', place, true);
      window.addEventListener('resize', place);
    }
    place();
  };

  const highlight = (index) => {
    active = index;
    [...list.children].forEach((item, i) => {
      item.classList.toggle('active', i === index);
      item.setAttribute('aria-selected', String(i === index));
    });
    const item = list.children[index];
    if (!item) return;
    input.setAttribute('aria-activedescendant', item.id);
    item.scrollIntoView({ block: 'nearest' });
  };

  function pick(index) {
    input.value = shown[index];
    close();
    // Other code listens to the field (the model suggestions follow the type); the list itself stays closed.
    picking = true;
    input.dispatchEvent(new Event('input', { bubbles: true }));
    picking = false;
  }

  input.addEventListener('input', () => {
    if (!picking) open();
  });
  input.addEventListener('click', () => {
    if (!isOpen()) open();
  });
  input.addEventListener('blur', close);
  input.addEventListener('keydown', (event) => {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault();
      if (!isOpen()) return open();
      const step = event.key === 'ArrowDown' ? 1 : -1;
      highlight((active + step + shown.length) % shown.length);
    } else if (event.key === 'Enter' && isOpen() && active >= 0) {
      // Picks the suggestion instead of submitting the form.
      event.preventDefault();
      pick(active);
    } else if (event.key === 'Escape' && isOpen()) {
      // Closes the list only: Escape on the form cancels the editing.
      event.preventDefault();
      event.stopPropagation();
      close();
    } else if (event.key === 'Tab') {
      close();
    }
  });
  return input;
}
