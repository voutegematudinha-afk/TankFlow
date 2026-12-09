const poloQr = (() => {
  'use strict';
  const get = id => document.getElementById(id);
  const guid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i;
  const status = { Draft: 'Rascunho', Planned: 'Planejada', Released: 'Liberada', InProgress: 'Em andamento', OnHold: 'Em HOLD',
    Completed: 'Concluída', Cancelled: 'Cancelada', Canceled: 'Cancelada' };
  const validTypes = new Set(['op', 'machine-maintenance', 'calibration-equipment', 'equipment-calibration']);
  const typeSelected = () => get('qrType').value;
  const selected = new Set();
  let ready = false, version = 0, searchVersion = 0;
  const base = '/api/polo-qr';
  const text = (tag, value, className) => {
    const node = document.createElement(tag);
    node.textContent = value;
    if (className) node.className = className;
    return node;
  };
  const button = (label, action) => {
    const node = text('button', label, 'btn');
    node.type = 'button';
    node.addEventListener('click', action);
    return node;
  };
  const scanPath = () => /^\/qr(?:\/|$)/i.test(location.pathname);
  const activate = view => document.querySelector('.nav-btn[data-view="' + view + '"]')?.click();
  const openLink = () => {
    if (!scanPath()) return false;
    activate('qr');
    return true;
  };

  function invalidate() {
    version++;
    get('qrPreview').replaceChildren();
    get('qrPrint').disabled = get('qrPdf').disabled = true;
    get('qrSelected').textContent = selected.size + ' de 20 registros selecionados';
    get('qrGenerate').disabled = !ready || !selected.size;
    get('qrFeedback').textContent = '';
  }

  async function search() {
    const request = ++searchVersion;
    const host = get('qrResults');
    const type = typeSelected();
    host.textContent = 'Consultando registros…';
    try {
      const path = type === 'op' ? '/orders' : '/assets/' + encodeURIComponent(type);
      const result = await api(base + path + '?q=' + encodeURIComponent(get('qrQuery').value.trim()));
      const rows = result.orders || result.assets;
      if (request !== searchVersion) return;
      ready = true;
      get('qrConfig').textContent = result.configured ? '' :
        'Modo local: gere uma prévia para conferir a etiqueta. Para emitir um QR válido, configure o endereço HTTPS do servidor POLO.';
      if (!result.configured) invalidate();
      else get('qrGenerate').disabled = !selected.size;
      host.replaceChildren();
      const ids = new Set();
      for (const row of rows) {
        ids.add(row.id);
        const node = text('label', '', 'qr-option');
        const check = document.createElement('input');
        check.type = 'checkbox';
        check.checked = selected.has(row.id);
        check.addEventListener('change', () => {
          if (check.checked && selected.size >= 20) {
            check.checked = false;
            get('qrFeedback').textContent = 'O limite é de 20 registros por lote.';
            return;
          }
          if (check.checked) selected.add(row.id);
          else selected.delete(row.id);
          invalidate();
        });
        const label = text('span', '');
        const details = type === 'op'
          ? [status[row.status] || row.status, row.productDescription]
          : [row.description, row.validityDate ? 'Validade: ' + datePt(row.validityDate) : 'Validade não cadastrada'];
        label.append(text('strong', row.orderNumber || row.tag), text('small', details.filter(Boolean).join(' · '), 'muted'));
        node.append(check, label);
        host.append(node);
      }
      if (!rows.length) host.append(text('p', 'Nenhum registro encontrado.', 'muted'));
      if (result.more) host.append(text('p', 'Mostrando os primeiros 20 registros. Refine a busca para ver outras.', 'muted'));
      if ([...selected].some(id => !ids.has(id))) {
        host.append(text('p', 'Há registros selecionados fora dos resultados atuais.', 'muted'));
      }
    } catch (error) {
      if (request === searchVersion) {
        ready = false;
        invalidate();
        host.textContent = 'Não foi possível buscar registros: ' + error.message;
      }
    }
  }

  function labelUrl(format) {
    return base + '/labels?' + new URLSearchParams({ids:[...selected].join(','), format, type: typeSelected()});
  }

  async function generate() {
    if (!ready || !selected.size) return;
    invalidate();
    const request = version;
    get('qrGenerate').disabled = true;
    get('qrFeedback').textContent = 'Gerando etiquetas…';
    try {
      const labels = await api(labelUrl('preview'));
      if (request !== version) return;
      for (const label of labels) {
        const card = text('article', '', 'qr-label');
        let code;
        if (label.image && label.url) {
          code = document.createElement('img');
          code.src = 'data:image/png;base64,' + label.image;
          code.alt = 'QR Code: ' + label.orderNumber;
        } else {
          card.classList.add('qr-sample');
          code = text('div', 'AMOSTRA — SEM QR', 'qr-placeholder');
        }
        const details = text('div', '');
        details.append(text('strong', label.orderNumber), text('p', label.description, 'muted'));
        card.append(text('header', 'POLO QR · ' + label.title), code, details);
        get('qrPreview').append(card);
      }
      const printable = labels.length > 0 && labels.every(label => label.url && label.image);
      get('qrPrint').disabled = get('qrPdf').disabled = !printable;
      if (printable) {
        get('qrFeedback').textContent = labels.length + ' etiqueta(s) pronta(s). Confirme o servidor antes de imprimir.';
        get('qrFeedback').append(text('small', ' Destino: ' + new URL(labels[0].url).origin, 'qr-origin'));
      } else {
        get('qrFeedback').textContent = 'Prévia de layout, sem código para escanear. Impressão e PDF estarão disponíveis após configurar o servidor.';
      }
    } catch (error) {
      if (request === version) get('qrFeedback').textContent = error.message;
    } finally {
      if (request === version) get('qrGenerate').disabled = false;
    }
  }

  async function pdf() {
    if (get('qrPdf').disabled) return;
    const request = version;
    get('qrPdf').disabled = true;
    try {
      const response = await api(labelUrl('pdf'), {}, 'raw');
      const blob = await response.blob();
      if (request !== version) return;
      const url = URL.createObjectURL(blob);
      const link = document.createElement('a');
      link.href = url;
      link.download = 'POLO-QR-etiquetas.pdf';
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 60000);
    } catch (error) {
      if (request === version) get('qrFeedback').textContent = error.message;
    } finally {
      if (request === version) get('qrPdf').disabled = false;
    }
  }

  const central = () => {
    history.replaceState(null, '', '/');
    open();
  };

  async function readRecord() {
    const host = get('qrRecord');
    const match = /^\/qr\/([^/]+)\/([^/]+)\/?$/.exec(location.pathname);
    host.replaceChildren(text('h2', 'Consulta de identificação'), button('Ir para POLO QR', central));
    if (!match || !validTypes.has(match[1]) || !guid.test(match[2])) {
      host.append(text('p', 'Identificação inválida. Confira a etiqueta.'));
      return;
    }

    const [, type, id] = match;
    const message = text('p', 'Consultando registro…', 'muted');
    host.append(message);
    try {
      if (type !== 'op') {
        const {asset, title} = await api(base + '/assets/' + type + '/' + id);
        if (!message.isConnected || !getSession()?.token) return;
        message.remove();
        host.querySelector('h2').textContent = asset.tag;
        host.append(text('p', title), text('p', asset.description || 'Categoria não informada.'),
          text('p', (type === 'machine-maintenance' ? 'Última manutenção: ' : 'Última calibração: ') + datePt(asset.lastDate)),
          text('p', 'Validade: ' + datePt(asset.validityDate)));
        const actions = text('div', '', 'toolbar qr-actions');
        actions.append(
          button('Ver ficha completa', () => openEquipmentDetail(type, asset.storedId)),
          button('Documentos', () => openEquipmentDetail(type, asset.storedId, 'documents')),
          button('Movimentações', () => openEquipmentDetail(type, asset.storedId, 'tracking')),
          button('Histórico', () => openEquipmentDetail(type, asset.storedId, 'history'))
        );
        host.append(actions);
        return;
      }
      const order = await api('/api/production-orders/' + id);
      if (!message.isConnected || !getSession()?.token) return;
      message.remove();
      host.prepend(text('p', 'Identificação digital · POLO QR', 'muted'));
      host.querySelector('h2').textContent = order.orderNumber;
      host.append(text('p', order.productDescription || order.productCode || 'Produto não informado.'),
        text('p', 'Situação: ' + (status[order.status] || order.status)));
      const meta = order.customMetadata || {};
      const end = meta.dateEnd || order.plannedEndDate;
      if (end) host.append(text('p', 'Fim previsto: ' + datePt(end)));
      const actions = text('div', '', 'toolbar qr-actions');
      actions.append(
        button('Roteiro, apontamentos e histórico', () => floorRoute.open(id)),
        button('Ver ficha completa', () => { activate('orders'); void showOrder(id); }),
        button('Pendências desta OP', () => { void openOrderPendencias(id); }),
        button('Documentos Data Book', () => { void openDataBookFromOverview(id); })
      );
      host.append(actions);
      if (order.operations?.length) {
        const steps = text('ul', '');
        for (const step of order.operations) steps.append(text('li', (step.description || step.sequence) +
          (step.status ? ' · ' + ({ Pending:'Pendente', Ready:'Pronta para iniciar', InProgress:'Em andamento', Completed:'Concluída',
            WaitingInspection:'Aguardando inspeção', InspectionFailed:'Inspeção reprovada', Skipped:'Ignorada' }[step.status] || step.status) : '')));
        host.append(text('h3', 'Etapas cadastradas'), steps);
      }
    } catch (error) {
      if (!message.isConnected) return;
      message.textContent = /^(403|404):/.test(error.message)
        ? (type === 'op' ? 'OP não encontrada ou não disponível para o seu perfil.' : 'Equipamento não encontrado ou indisponível.')
        : /^(401):/.test(error.message) ? 'Entre para consultar este registro.' : 'Não foi possível consultar o registro. Tente novamente.';
    }
  }

  function open() {
    if (!getSession()?.token) return;
    get('pageTitle').textContent = 'POLO QR';
    const scanning = scanPath();
    get('qrRecord').classList.toggle('hidden', !scanning);
    get('qrCentral').classList.toggle('hidden', scanning);
    if (scanning) void readRecord();
    else void search();
  }

  get('qrType').addEventListener('change', () => {
    get('qrQuery').value = '';
    get('qrQuery').placeholder = typeSelected() === 'op' ? 'Número da OP ou descrição' : 'TAG ou categoria';
    selected.clear();
    ready = false;
    invalidate();
    void search();
  });
  get('qrSearch').addEventListener('submit', event => { event.preventDefault(); void search(); });
  get('qrClear').addEventListener('click', () => {
    selected.clear();
    invalidate();
    get('qrResults').querySelectorAll('input:checked').forEach(check => { check.checked = false; });
  });
  get('qrGenerate').addEventListener('click', generate);
  get('qrPrint').addEventListener('click', () => window.print());
  get('qrPdf').addEventListener('click', pdf);
  return {open, openLink};
})();
