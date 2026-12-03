import { api } from '../api.js';
import { errorBox, h, replace, toast, writeSetting } from '../dom.js';
import { f, t } from '../i18n.js';
import { focusSearch, listTitle, listToolbar, marked, readSort, sortHeader, sortSelect } from '../list-toolbar.js';
import { addItemPanel } from '../item-form.js';
import { peopleDatalist } from '../person-input.js';
import { formatDate, hasRole, isBlank, personLinks, setPeople, sortPeople } from '../logic.js';
import { looseKey, queryWords, textMatches } from '../search-logic.js';
import { invalidateDevices } from './devices.js';

// The optional fields of a person besides the name, in the order of the forms (src/people.ts PERSON_TEXT_FIELDS).
const FIELDS = [
  { key: 'rank', label: t('Звание'), max: 100 },
  { key: 'position', label: t('Должность'), max: 200 },
  { key: 'section', label: t('Секция'), max: 100 },
  { key: 'phone', label: t('Моб. телефон'), max: 50, type: 'tel' },
  { key: 'note', label: t('Примечание'), max: 500 },
];

// The columns, keys of PERSON_SORT_KEYS (logic.js); the last column of the table holds the buttons.
const COLUMNS = [
  { key: 'id', label: '№' },
  { key: 'rank', label: t('Звание') },
  { key: 'name', label: 'ПІБ' },
  { key: 'position', label: t('Должность') },
  { key: 'section', label: t('Секция') },
  { key: 'phone', label: t('Моб. телефон') },
  { key: 'note', label: t('Примечание') },
  { key: 'user', label: t('Пользователь компьютеров') },
  { key: 'owner', label: t('МВО компьютеров') },
  { key: 'items', label: t('МВО майна') },
  { key: 'updated', label: t('Изменено') },
];

// Survives navigation to a device and back; the sort is remembered in the browser.
const state = { query: '', sort: readSort('people.sort', COLUMNS, { key: 'id', direction: 'asc' }) };

// О/С (особовий склад): people devices and property are linked to by number — the actual user and the person
// materially responsible (МВО). The number stays: it tells namesakes apart in the forms («ПІБ · #12»).
// personId: the card of one person (#/people/12), linked from devices, property and the journal.
export async function renderPeople(context, personId = null) {
  const { main } = context;
  replace(main, h('p', { class: 'muted' }, t('Загрузка…')));
  let people;
  let devices;
  let items;
  try {
    [{ people }, { devices }, { items }] = await Promise.all([api('/people'), api('/devices'), api('/items')]);
  } catch (error) {
    replace(main, h('h1', {}, t('Особовий склад')), errorBox(error, () => renderPeople(context, personId)));
    return;
  }
  if (personId !== null) {
    // The МВО field of the property form shows names by number.
    setPeople(people);
    drawPerson(context, people, devices, items, personId, { editing: false, addingItem: false });
    return;
  }
  const links = personLinks(devices);
  // Items of property each person is responsible for.
  for (const item of items) {
    if (item.ownerId === null) continue;
    if (!links.has(item.ownerId)) links.set(item.ownerId, { userId: [], ownerId: [] });
    const own = links.get(item.ownerId);
    own.items = (own.items ?? 0) + 1;
  }
  draw(context, people, links, { editing: null, adding: false });
}

// Escape cancels the editing, as the «Отмена» button.
const escapeTo = (cancel) => (event) => {
  if (event.key !== 'Escape') return;
  event.preventDefault();
  cancel();
};

const DELETE_BLOCKED = () => t('Сначала уберите человека из карточек устройств и из майна');

// The inputs of a new or changed person: { name, rank, position, section, phone, note }.
function personInputs(person = {}) {
  const inputs = {
    name: h('input', { value: person.name ?? '', maxlength: '200', placeholder: 'Прізвище Ім’я По батькові', 'aria-label': 'ПІБ', required: true }),
  };
  for (const field of FIELDS) {
    inputs[field.key] = h('input', {
      value: person[field.key] ?? '',
      maxlength: String(field.max),
      type: field.type,
      placeholder: field.label,
      'aria-label': field.label,
    });
  }
  return inputs;
}

// The body of POST/PATCH /people.
function personBody(inputs) {
  return Object.fromEntries(Object.entries(inputs).map(([key, input]) => [key, input.value]));
}

// The mobile phone as a link that calls it.
function phoneLink(phone, words = []) {
  if (isBlank(phone)) return '';
  return h('a', { href: 'tel:' + phone.replace(/[^\d+]/g, '') }, marked(phone, words));
}

function draw(context, people, links, view) {
  const { me, main } = context;
  const redraw = (changes = {}) => draw(context, people, links, { ...view, ...changes });
  const reload = () => renderPeople(context);
  const editor = hasRole(me, 'editor');
  const cancelEdit = () => redraw({ editing: null });

  const tbody = h('tbody');
  const count = h('p', { class: 'muted count' });
  const fill = () => {
    const words = queryWords(state.query);
    const shown = sortPeople(people.filter((person) => matches(person, words)), links, state.sort.key, state.sort.direction);
    count.textContent = shown.length === people.length ? f('Всего: {0}', people.length) : f('Найдено: {0} из {1}', shown.length, people.length);
    replace(tbody, shown.map((person) => row(person, words)));
    if (shown.length === 0) {
      replace(tbody, h('tr', { class: 'empty-row' }, h('td', { colspan: String(COLUMNS.length + 1), class: 'empty' }, t('Ничего не найдено.'))));
    }
  };

  const headRow = h('tr');
  const drawHead = () => replace(headRow, COLUMNS.map((column) => sortHeader(column, state.sort, sortBy)), h('th'));
  const sortBy = (sort) => {
    state.sort = sort;
    writeSetting('people.sort', sort);
    sorting.value = `${sort.key}:${sort.direction}`;
    drawHead();
    fill();
  };
  const sorting = sortSelect(COLUMNS, state.sort, sortBy);

  function row(person, words) {
    const own = links.get(person.id) ?? { userId: [], ownerId: [] };
    if (view.editing === person.id) return editRow(person, own);
    return h(
      'tr',
      { id: 'person-' + person.id },
      h('td', { class: 'mono muted', 'data-col': 'id' }, marked('#' + person.id, words)),
      h('td', { 'data-col': 'rank' }, marked(person.rank, words)),
      h('td', { 'data-col': 'name' }, h('a', { href: '#/people/' + person.id }, marked(person.name, words))),
      h('td', { 'data-col': 'position' }, marked(person.position, words)),
      h('td', { 'data-col': 'section', 'data-label': t('Секция') }, marked(person.section, words)),
      h('td', { class: 'nowrap', 'data-col': 'phone' }, phoneLink(person.phone, words)),
      h('td', { class: 'comment', 'data-col': 'note', title: person.note || undefined }, marked(person.note, words)),
      h('td', { 'data-col': 'user', 'data-label': t('Пользователь') }, deviceList(own.userId)),
      h('td', { 'data-col': 'owner', 'data-label': t('МВО компьютеров') }, deviceList(own.ownerId)),
      h('td', { class: 'nowrap', 'data-col': 'items', 'data-label': t('МВО майна') }, itemsLink(person.id, own.items)),
      h('td', { class: 'muted small nowrap', 'data-col': 'updated', title: person.updatedBy }, formatDate(person.updatedAt)),
      h(
        'td',
        { class: 'row-actions' },
        editor && h('button', { class: 'button small', type: 'button', onclick: () => redraw({ editing: person.id, adding: false }) }, t('Изменить')),
      ),
    );
  }

  function editRow(person, own) {
    const inputs = personInputs(person);
    const linked = own.userId.length + own.ownerId.length + (own.items ?? 0);
    const save = async () => {
      try {
        await api('/people/' + person.id, { method: 'PATCH', body: personBody(inputs) });
        invalidateDevices();
        toast(t('Сохранено.'));
        await reload();
      } catch (error) {
        toast(error.message, 'error');
      }
    };
    const remove = async () => {
      if (!confirm(f('Удалить «{0}» (#{1}) из особового склада? Номер больше не будет использован.', person.name, person.id))) return;
      try {
        await api('/people/' + person.id, { method: 'DELETE' });
        toast(t('Удалено.'));
        await renderPeople(context);
      } catch (error) {
        toast(error.message, 'error');
      }
    };
    return h(
      'tr',
      { id: 'person-' + person.id, class: 'focused', onkeydown: escapeTo(cancelEdit) },
      h('td', { class: 'mono muted', 'data-col': 'id' }, '#' + person.id),
      h('td', { 'data-col': 'rank' }, inputs.rank),
      h('td', { 'data-col': 'name' }, inputs.name),
      h('td', { 'data-col': 'position' }, inputs.position),
      h('td', { 'data-col': 'section' }, inputs.section),
      h('td', { 'data-col': 'phone' }, inputs.phone),
      h('td', { 'data-col': 'note' }, inputs.note),
      h('td', { 'data-col': 'user', 'data-label': t('Пользователь') }, deviceList(own.userId)),
      h('td', { 'data-col': 'owner', 'data-label': t('МВО компьютеров') }, deviceList(own.ownerId)),
      h('td', { class: 'nowrap', 'data-col': 'items', 'data-label': t('МВО майна') }, itemsLink(person.id, own.items)),
      h('td', { 'data-col': 'updated' }),
      h(
        'td',
        { class: 'row-actions' },
        h('button', { class: 'button small primary', type: 'button', onclick: save }, t('Сохранить')),
        h('button', { class: 'button small', type: 'button', title: t('Отмена (Esc)'), onclick: cancelEdit }, t('Отмена')),
        hasRole(me, 'admin') &&
          h(
            'button',
            { class: 'button small danger', type: 'button', disabled: linked > 0, title: linked > 0 ? DELETE_BLOCKED() : undefined, onclick: remove },
            t('Удалить'),
          ),
      ),
    );
  }

  const { toolbar, search } = listToolbar({
    name: 'people-filter',
    placeholder: t('Поиск: ПІБ, звание, должность, секция, телефон, примечание, номер'),
    query: state.query,
    onQuery: (query) => {
      state.query = query;
      fill();
    },
    extra: [sorting],
    actions: [
      editor &&
        !view.adding &&
        h('button', { class: 'button primary', type: 'button', title: t('Добавить человека'), onclick: () => redraw({ adding: true, editing: null }) }, t('+ Добавить')),
    ],
  });

  const panel = editor && view.adding && h('section', { class: 'panel add-panel' }, h('h2', {}, t('Добавить человека')), addForm(reload, () => redraw({ adding: false })));
  replace(
    main,
    listTitle(
      t('Особовий склад'),
      t('Люди, к которым привязаны компьютеры и майно по номеру: пользователь по факту и матеріально відповідальна особа (МВО) по ведомости. Номер не меняется и не используется повторно.'),
    ),
    panel,
    toolbar,
    count,
    h(
      'div',
      { class: 'table-wrap table-scroll' },
      h(
        'table',
        { class: 'people' },
        h('thead', {}, headRow),
        tbody,
      ),
    ),
  );
  drawHead();
  fill();
  if (panel) {
    window.scrollTo(0, 0);
    panel.querySelector('input')?.focus();
  } else if (view.editing !== null) {
    tbody.querySelector("tr.focused td[data-col='name'] input")?.focus();
  } else {
    focusSearch(search, state.query);
  }
}

// The card of one person: name and details, the computers where the person is the user or the МВО, the property.
function drawPerson(context, people, devices, items, id, view) {
  const { me, main } = context;
  const back = h('a', { class: 'back', href: '#/people' }, t('← Особовий склад'));
  const person = people.find((p) => p.id === id);
  if (!person) {
    replace(main, back, h('div', { class: 'notice notice-error' }, h('p', {}, f('Человека #{0} нет в особовом складе: его удалили или номер неверный.', id))));
    return;
  }
  const redraw = (changes = {}) => drawPerson(context, people, devices, items, id, { ...view, ...changes });
  const live = devices.filter((device) => !device.deleted);
  const asUser = live.filter((device) => device.data.userId === id);
  const asOwner = live.filter((device) => device.data.ownerId === id);
  const own = items.filter((item) => item.ownerId === id);
  const linked = asUser.length + asOwner.length + own.length;

  const remove = async () => {
    if (!confirm(f('Удалить «{0}» (#{1}) из особового склада? Номер больше не будет использован.', person.name, person.id))) return;
    try {
      await api('/people/' + person.id, { method: 'DELETE' });
      toast(t('Удалено.'));
      location.hash = '#/people';
    } catch (error) {
      toast(error.message, 'error');
    }
  };

  let head;
  if (view.editing) {
    const cancel = () => redraw({ editing: false });
    const inputs = personInputs(person);
    head = h(
      'form',
      {
        class: 'panel inline-form people-form',
        onkeydown: escapeTo(cancel),
        onsubmit: async (event) => {
          event.preventDefault();
          try {
            await api('/people/' + person.id, { method: 'PATCH', body: personBody(inputs) });
            invalidateDevices();
            toast(t('Сохранено.'));
            await renderPeople(context, id);
          } catch (error) {
            toast(error.message, 'error');
          }
        },
      },
      Object.values(inputs),
      h('button', { class: 'button primary', type: 'submit' }, t('Сохранить')),
      h('button', { class: 'button', type: 'button', title: t('Отмена (Esc)'), onclick: cancel }, t('Отмена')),
    );
  } else {
    // «№12 · солдат · оператор · Секция: 3 · +380…»; the note under it.
    const details = [
      `№${person.id}`,
      person.rank,
      person.position,
      isBlank(person.section) ? '' : `${t('Секция')}: ${person.section}`,
      phoneLink(person.phone),
    ].filter((part) => part !== '' && part !== null && part !== undefined);
    head = h(
      'div',
      { class: 'card-head' },
      h(
        'div',
        {},
        h('h1', {}, person.name),
        h('p', { class: 'muted' }, details.map((part, index) => [index > 0 ? ' · ' : '', part])),
        !isBlank(person.note) && h('p', { class: 'muted' }, person.note),
      ),
      h(
        'div',
        { class: 'actions' },
        hasRole(me, 'editor') && h('button', { class: 'button primary', type: 'button', onclick: () => redraw({ editing: true, addingItem: false }) }, t('Изменить')),
        hasRole(me, 'admin') &&
          h(
            'button',
            { class: 'button danger', type: 'button', disabled: linked > 0, title: linked > 0 ? DELETE_BLOCKED() : undefined, onclick: remove },
            t('Удалить'),
          ),
      ),
    );
  }

  const deviceTable = (list) =>
    list.length === 0
      ? h('p', { class: 'muted' }, t('Нет.'))
      : h(
          'div',
          { class: 'table-wrap' },
          h(
            'table',
            {},
            h('thead', {}, h('tr', {}, h('th', {}, t('Имя компьютера')), h('th', {}, t('Модель')), h('th', {}, t('Серийный номер')), h('th', {}, t('Комментарий')))),
            h(
              'tbody',
              {},
              list.map((device) =>
                h(
                  'tr',
                  {},
                  h('td', {}, h('a', { href: '#/devices/' + encodeURIComponent(device.id) }, isBlank(device.data.hostname) ? device.id : device.data.hostname)),
                  h('td', {}, [device.data.manufacturer, device.data.model].filter((v) => !isBlank(v)).join(' ')),
                  h('td', { class: 'mono' }, device.data.serial ?? ''),
                  h('td', { class: 'comment', title: device.data.comment || undefined }, device.data.comment ?? ''),
                ),
              ),
            ),
          ),
        );

  // Property is added right here: the form starts with this person as the МВО.
  const editor = hasRole(me, 'editor');
  const itemPanel =
    editor &&
    view.addingItem &&
    addItemPanel({
      items,
      people,
      defaults: { ownerId: id },
      onAdded: () => renderPeople(context, id),
      onCancel: () => redraw({ addingItem: false }),
    });

  replace(
    main,
    back,
    head,
    h('section', { class: 'panel' }, h('h2', {}, f('Пользователь компьютеров ({0})', asUser.length)), deviceTable(asUser)),
    h('section', { class: 'panel' }, h('h2', {}, f('МВО компьютеров ({0})', asOwner.length)), deviceTable(asOwner)),
    h(
      'section',
      { class: 'panel' },
      h(
        'div',
        { class: 'panel-head' },
        h('h2', {}, f('МВО майна ({0})', own.length), own.length > 0 ? ' ' : '', own.length > 0 && h('a', { class: 'small', href: '#/items/owner/' + id }, t('открыть в «Майне»'))),
        editor &&
          !view.addingItem &&
          h('button', { class: 'button primary', type: 'button', title: t('Добавить майно'), onclick: () => redraw({ addingItem: true, editing: false }) }, t('+ Добавить')),
      ),
      itemPanel,
      own.length === 0
        ? h('p', { class: 'muted' }, t('Нет.'))
        : h(
            'div',
            { class: 'table-wrap' },
            h(
              'table',
              {},
              h('thead', {}, h('tr', {}, h('th', {}, t('Тип')), h('th', {}, t('Модель')), h('th', {}, t('Серийный номер')), h('th', {}, t('Место')), h('th', {}, t('Примечание')))),
              h(
                'tbody',
                {},
                own.map((item) =>
                  h(
                    'tr',
                    {},
                    h('td', {}, item.type),
                    h('td', {}, item.model),
                    h('td', { class: 'mono' }, item.serial),
                    h('td', {}, item.location),
                    h('td', { class: 'comment', title: item.note || undefined }, item.note),
                  ),
                ),
              ),
            ),
          ),
    ),
    h('p', { class: 'muted small', title: person.updatedBy }, f('Изменено {0}', formatDate(person.updatedAt))),
    itemPanel && peopleDatalist(people),
  );
  if (view.editing) {
    head.querySelector('input')?.focus();
  } else if (itemPanel) {
    itemPanel.scrollIntoView({ block: 'center' });
    itemPanel.querySelector('input')?.focus();
  }
}

function addForm(reload, cancel) {
  const inputs = personInputs();
  const save = h('button', { class: 'button primary', type: 'submit' }, t('Добавить'));
  return h(
    'form',
    {
      class: 'inline-form people-form',
      onkeydown: escapeTo(cancel),
      onsubmit: async (event) => {
        event.preventDefault();
        save.disabled = true;
        try {
          const { person } = await api('/people', { method: 'POST', body: personBody(inputs) });
          toast(f('Добавлен: {0}, №{1}.', person.name, person.id));
          state.query = '';
          await reload();
        } catch (error) {
          save.disabled = false;
          toast(error.message, 'error');
        }
      },
    },
    Object.values(inputs),
    save,
    h('button', { class: 'button', type: 'button', title: t('Отмена (Esc)'), onclick: cancel }, t('Отмена')),
  );
}

// As in the device list: every word somewhere, as typed or in another alphabet; the phone also by its digits alone.
function matches(person, words) {
  if (words.length === 0) return true;
  const phoneDigits = (person.phone ?? '').replace(/\D/g, '');
  const text = [`#${person.id}`, person.name, ...FIELDS.map((field) => person[field.key] ?? ''), phoneDigits].join('\n').toLowerCase();
  const key = looseKey(text).key;
  return words.every((word) => textMatches(text, word, key));
}

function itemsLink(personId, count) {
  if (!count) return h('span', { class: 'muted' }, '—');
  return h('a', { href: '#/items/owner/' + personId }, f('{0} шт.', count));
}

function deviceList(list) {
  if (list.length === 0) return h('span', { class: 'muted' }, '—');
  return list.map((device, index) => [
    index > 0 ? ', ' : '',
    h('a', { href: '#/devices/' + encodeURIComponent(device.id) }, isBlank(device.data.hostname) ? device.id : device.data.hostname),
  ]);
}
