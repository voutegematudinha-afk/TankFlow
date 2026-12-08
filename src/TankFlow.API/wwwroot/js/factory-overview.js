/* TankFlow: bounded operational lists shared by the Dashboard and Central de Pendências. */
const factoryOverview = (() => {
  'use strict';
  const version = '0.4.10';
  const pageSize = 24;
  const horizon = 7;
  const get = id => document.getElementById(id);
  const escape = value => String(value ?? '').replace(/[&<>"']/g, c =>
    ({'&':'&amp;', '<':'&lt;', '>':'&gt;', '"':'&quot;', "'":'&#39;'}[c]));
  const safeId = value => /^[\w-]{1,100}$/.test(String(value || '')) ? String(value) : '';
  const label = {critical:'Críticas', late:'Atrasadas', today:'Hoje', soon:'Próximas', all:'Todas'};
  const types = {orders:'Produção', documents:'Data Book', maintenance:'Manutenção', calibration:'Calibração'};
  const normalize = text => String(text || '').toLocaleLowerCase('pt-BR').normalize('NFD').replace(/[\u0300-\u036f]/g, '');
  const sources = [
    ['machine-maintenance', 'maintenance', 'Manutenção de máquina'],
    ['calibration-equipment', 'calibration', 'Calibração de solda'],
    ['equipment-calibration', 'calibration', 'Calibração de equipamento']
  ];
  const keysOf = row => {
    if (!row) return dataBookDocCategories.map(category => category.key);
    let keys = row.keys;
    if (typeof keys === 'string') {
      try { keys = JSON.parse(keys); } catch { keys = null; }
    }
    return Array.isArray(keys) && keys.length ? keys : dataBookDocCategories.map(category => category.key);
  };
  const dayDiff = (from, to) => {
    const date = String(to || '').slice(0, 10);
    if (!/^\d{4}-\d{2}-\d{2}$/.test(date)) return null;
    const days = daysBetweenDateKeys(from, date);
    return Number.isFinite(days) ? days : null;
  };
  const isFutureStart = (order, today) => dayDiff(today, order.dateStart) > 0;
  const isActive = (order, state, hidden) => !hidden.has(order.id) && state !== 'closed'
    && !['Cancelled', 'Canceled'].includes(order.status)
    && (order.status !== 'Completed' || state === 'reopened');

  function orderState(order, today, archiveState) {
    if (order.status === 'Cancelled') return {state:'Cancelada',appearance:'Draft',late:false};
    if (order.status === 'Completed' && archiveState !== 'reopened') return {state:'Concluída',appearance:'Completed',late:false};
    const days = dayDiff(today, order.dateEnd);
    const late = days !== null && days < 0;
    if (order.status === 'OnHold') return {state:'Em HOLD',appearance:'OnHold',late};
    if (isFutureStart(order,today)) return {state:'Não iniciada',appearance:'Draft',late};
    return {state:'Em andamento',appearance:'InProgress',late};
  }
  function firstByParent(records) {
    const result = new Map();
    for (const r of records) if (!result.has(r.parentId)) result.set(r.parentId, r);
    return result;
  }

  function documentCoverage(order, coverage, models) {
    const model = models.get(order.id);
    const keys = new Set(keysOf(model));
    const valid = new Set(coverage[order.id] || []);
    const categories = dataBookDocCategories.filter(c => keys.has(c.key));
    const missing = categories.filter(c => !valid.has(c.key));
    return {model, categories, missing, filled:categories.length - missing.length};
  }

  function dueLabel(days) {
    if (days === null) return 'Sem prazo informado';
    if (days === 0) return 'Vence hoje';
    return days < 0 ? `${-days} d de atraso` : `Em ${days} d`;
  }

  async function collect() {
    const groups = {
      tracking: api('/api/pending/tracking'),
      orders: Promise.all([api('/api/production-orders'), api('/api/custom-records/archive-state'), api('/api/custom-records/completed-hidden')]),
      documents: Promise.all([api('/api/databook-documents/coverage'), api('/api/custom-records/databook-model')]),
      archive: api('/api/custom-records/equipment-archive'),
      'machine-category': api('/api/custom-records/machine-category'),
      'equipment-category': api('/api/custom-records/equipment-category'),
      ...Object.fromEntries(sources.map(([type]) => [type, api('/api/custom-records/' + type)]))
    };
    const names = Object.keys(groups);
    const results = Object.fromEntries((await Promise.allSettled(Object.values(groups))).map((item, i) => [names[i], item]));
    const failed = names.filter(name => results[name].status !== 'fulfilled');
    const today = localDateKey();
    const entries = new Map();
    const observedAt = new Date().toISOString();
    const add = item => entries.set(item.key, {...item,observedAt});
    const [orders, orderStates, hiddenRows] = results.orders.value || [[], [], []];
    const states = firstByParent(orderStates), hidden = new Set(hiddenRows.map(r => r.parentId));
    const active = orders.filter(o => isActive(o, states.get(o.id)?.status, hidden));
    const completed = orders.filter(o => o.status === 'Completed' && !hidden.has(o.id) && states.get(o.id)?.status !== 'reopened');
    const docsReady = results.orders.status === 'fulfilled' && results.documents.status === 'fulfilled';
    const [coverage, modelRows] = results.documents.value || [{}, []];
    const models = firstByParent(modelRows);
    const assessedDocs=[];
    let inProgress = 0, waiting = 0, holds = 0, due = 0;
    for (const order of active) {
      const days = dayDiff(today, order.dateEnd);
      const hold = order.status === 'OnHold';
      const future = isFutureStart(order, today);
      const base = {id:order.id, reference:order.orderNumber, context:order.customerName,
        work:order.projectWork, owner:order.responsible, date:order.dateEnd, days};
      const {state} = orderState(order,today,states.get(order.id)?.status);
      if (state === 'Em HOLD') holds++;
      else if (state === 'Não iniciada') waiting++;
      else inProgress++;
      if (days !== null && days >= 0 && days <= horizon) due++;
      if (hold || (days !== null && days <= horizon)) {
        add({...base, key:'order:' + order.id, type:'orders', critical:hold, title:hold ? 'OP bloqueada (HOLD)' : 'Prazo da OP',
          detail:hold && order.holdNotes ? order.holdNotes : order.productDescription});
      }
      if (docsReady && !future) {
        const doc = documentCoverage(order, coverage, models);
        assessedDocs.push({order, complete:doc.missing.length===0 && doc.categories.length>0});
        if (doc.missing.length) add({...base, key:'doc:' + order.id, type:'documents', title:'Data Book incompleto',
          detail:`${doc.missing.length} de ${doc.categories.length} pastas sem arquivo: ${doc.missing.map(c => c.label).join(', ')}`});
      }
    }
    const archives = results.archive.value || [];
    const archived = new Set(archives.map(r => r.originalType + ':' + (r.originalId || r.parentId)));
    const categories = {
      'machine-maintenance': new Set((results['machine-category'].value || []).map(row => row.id)),
      'equipment-calibration': new Set((results['equipment-category'].value || []).map(row => row.id))
    };
    if (!failed.includes('archive')) for (const [source, type, title] of sources) {
      for (const asset of results[source].value || []) {
        if (!safeId(asset.id) || archived.has(source + ':' + asset.id) || (categories[source] && !categories[source].has(asset.categoryId))) continue;
        const days = dayDiff(today, asset.validityDate);
        if (days === null || days > horizon) continue;
        add({key:source + ':' + asset.id, id:asset.id, type, source, title, reference:asset.tag || 'Sem TAG',
          date:asset.validityDate, owner:asset.responsible, days, critical:type === 'calibration' && days < 0});
      }
    }
    const pending = [...entries.values()].sort((a, b) => Number(!!b.critical) - Number(!!a.critical)
      || (a.days ?? Infinity) - (b.days ?? Infinity) || String(a.reference).localeCompare(String(b.reference), 'pt-BR'));
    if(failed.includes('tracking'))for(const item of pending)item.trackingUnavailable=true;
    const tracked = pendingFollowup.combine(pending, results.tracking.value || []);
    return {tracked, active, completed, assessedDocs, today, pending, inProgress, waiting, holds, due, total:active.length, closed:completed.length, failed, docsReady};
  }

  let loading;
  const snapshot = () => loading ??= collect().finally(() => { loading = null; });
  const inTab = (item, tab) => tab === 'all' || (tab === 'critical' && item.critical)
    || (tab === 'late' && item.days !== null && item.days < 0)
    || (tab === 'today' && item.days === 0) || (tab === 'soon' && item.days > 0 && item.days <= horizon);
  const by = (items, type) => items.filter(item => item.type === type);
  function action(item) {
    const id = safeId(item.id);
    if (!id) return '';
    const text = item.type === 'documents' ? 'Abrir Data Book' : item.type === 'orders' ? 'Abrir OP' : 'Abrir TAG';
    const kind = item.source || item.type;
    return `<button class="btn sm" type="button" data-factory-open="${escape(kind)}" data-record="${id}">${text}</button>`;
  }
  function row(item, follow=false) {
    const context = [types[item.type], item.work, item.context].filter(Boolean).map(escape).join(' · ');
    return `<article class="factory-task ${item.critical ? 'critical' : ''}">
      <div><strong>${escape(item.reference)} · ${escape(item.title)}</strong>
        <p class="muted">${context}${item.owner ? ' · Resp.: ' + escape(item.owner) : ''}</p>
        <small>${item.critical ? 'Crítica' : item.days !== null && item.days <= 0 ? 'Alta · prazo atingido' : item.archivedTracking ? 'Histórico' : 'Acompanhar'} · ${item.trackingUnavailable ? 'Acompanhamento indisponível' : escape(pendingFollowup.captions[item.tracking?.status || 'open'])}${item.tracking?.due ? ' · Resolver até '+escape(datePt(item.tracking.due)) : ''}</small>
        ${follow ? '<small>'+ (item.tracking ? 'Identificação registrada: '+escape(formatDateTime(item.tracking.identified)) : 'Observada nesta consulta: '+escape(formatDateTime(item.observedAt)))+'</small>' : ''}
        ${item.detail ? `<p>${escape(item.detail)}</p>` : ''}</div>
      <div class="factory-task-action"><span class="factory-due">${item.critical ? '<strong>Crítica</strong> · ' : ''}${escape(dueLabel(item.days))}${item.date && item.days !== null ? ' · ' + escape(datePt(String(item.date).slice(0,10))) : ''}</span>${item.archivedTracking ? '' : action(item)}${follow && !data.failed.includes('tracking') ? '<button class="btn sm" data-follow="'+escape(item.key)+'">Acompanhamento</button>' : ''}</div>
    </article>`;
  }
  const loadingText = '<p class="muted" role="status">Consultando registros…</p>';
  const missingSources = data => data.failed.length ? '<p class="factory-warning" role="status">Alguns dados não foram carregados. Use Atualizar para tentar novamente.</p>' : '';

  let metricGroups = [];
  function management(d, effort) {
    metricGroups=[];
    if (d.failed.includes('orders')) return '<p class="factory-warning">Indicadores de gestão indisponíveis: falha na consulta das OPs.</p>';
    const fmt=n=>n.toLocaleString('pt-BR',{maximumFractionDigits:2});
    const group=(title,summary,rows,detail)=>{
      const idx=metricGroups.push({rows,detail})-1;
      return '<details class="factory-metric" data-metric="'+idx+'"><summary>'+escape(title)+' · '+escape(summary)+'</summary><div></div></details>';
    };
    const closed=new Set(d.completed.map(o=>o.id));
    const planned=[...d.active,...d.completed].filter(o=>{const days=dayDiff(d.today,o.dateEnd);return days!==null && days<=0;});
    const achieved=planned.filter(o=>closed.has(o.id));
    const recent=d.completed.filter(o=>{
      const day=o.actualEndDate && localDateKey(new Date(/(Z|[+-]\d\d:\d\d)$/.test(o.actualEndDate)?o.actualEndDate:o.actualEndDate+'Z'));
      const gap=day && dayDiff(d.today,day);return typeof gap==='number' && gap<=0 && gap>-7;
    });
    const works=new Map();
    for(const o of d.active){if(o.projectWork){const a=works.get(o.projectWork)||[];a.push(o);works.set(o.projectWork,a);}}
    const blocked=[...works.values()].filter(orders=>orders.every(o=>o.status==='OnHold'));
    let html='<section class="panel"><h3>Produção e planejamento</h3>'+
      group('Marcos de entrega até hoje',planned.length ? achieved.length+' de '+planned.length+' OPs concluídas ('+fmt(100*achieved.length/planned.length)+'%)' : 'Nenhuma OP prevista no período',planned,o=>'Prevista: '+datePt(o.dateEnd)+' · '+(closed.has(o.id)?'Concluída':'Aberta'))+
      '<small>Compara conclusões e datas previstas das OPs com entrega até hoje. Não mede percentual físico de fabricação.</small>'+
      group('Produção nos últimos 7 dias',recent.length+' OP(s) concluída(s)',recent,o=>'Conclusão: '+datePt(o.actualEndDate))+
      group('Obras com todas as OPs ativas em HOLD',blocked.length+' obra(s)',blocked.flat(),o=>o.projectWork+' · HOLD');
    if(d.docsReady) {
      const ready=d.assessedDocs.filter(x=>x.complete).map(x=>x.order);
      html+=group('Data Books com todas as pastas previstas preenchidas',ready.length+' de '+d.assessedDocs.length+' OPs ativas avaliadas',ready,()=> 'Cobertura de arquivos; não implica aprovação técnica.');
    } else html+='<p class="factory-warning">Cobertura documental indisponível.</p>';
    if(!effort) return html+'<p class="factory-warning">Horas indisponíveis. Atualize o Dashboard.</p></section>';
    const hours=new Map(effort.map(e=>[e.id,e]));
    const scheduled=d.active.filter(o=>hours.get(o.id)?.dated>0);
    const sum=k=>scheduled.reduce((n,o)=>n+hours.get(o.id)[k],0);
    html+=group('Avanço dos processos com data prevista',scheduled.length
      ? sum('finished')+' concluído(s) / '+sum('expected')+' previsto(s) até hoje, de '+sum('dated')+' programados' : 'Nenhum processo com data prevista',
      scheduled,o=>hours.get(o.id).finished+' concluído(s) · '+hours.get(o.id).expected+' previsto(s) até hoje · '+hours.get(o.id).dated+' programado(s)')+
      '<small>Cada processo conta uma vez. Processos sem data ficam fora da comparação.</small>';
    const comparable=d.active.filter(o=>hours.get(o.id)?.planned!=null && hours.get(o.id)?.actual!=null);
    const total=key=>fmt(comparable.reduce((sum,o)=>sum+hours.get(o.id)[key],0));
    return html+group('Horas nas OPs ativas com apontamento e roteiro',comparable.length ? total('planned')+' h padrão / '+total('actual')+' h apontadas' : 'Sem base comparável',comparable,o=>fmt(hours.get(o.id).planned)+' h padrão / '+fmt(hours.get(o.id).actual)+' h apontadas')+
      group('OPs sem comparação de horas',(d.active.length-comparable.length)+' OP(s)',d.active.filter(o=>hours.get(o.id)?.actual==null||hours.get(o.id)?.planned==null),()=> 'Roteiro ou apontamento válido não disponível')+'</section>';
  }
  function metricRows(box, offset=0){
    const group=metricGroups[Number(box.dataset.metric)]; if(!group)return;
    const div=box.querySelector('div');
    div.innerHTML=group.rows.slice(offset,offset+24).map(o=>'<p>'+action({id:o.id,type:'orders'})+' '+escape(o.orderNumber)+' · '+escape(group.detail(o))+'</p>').join('') || '<p>Nenhum registro.</p>';
    for(const [label,next] of [['Anterior',offset-24],['Próxima',offset+24]])if(next>=0 && next<group.rows.length){
      const b=document.createElement('button'); b.className='btn'; b.textContent=label; b.onclick=()=>metricRows(box,next);div.append(b);
    }
  }

  let dashboardRequest=0;
  async function dashboard() {
    const serial=++dashboardRequest;
    const host = get('factoryDashboard');
    if (!host || !getSession()?.token) return;
    host.innerHTML = loadingText;
    loadExternalEquipmentDashboard();
    try {
      const [d,effort]=await Promise.all([snapshot(),api('/api/dashboard/effort?asOf='+localDateKey()).catch(()=>null)]);
      if(serial!==dashboardRequest)return;
      const {pending}=d;
      const card = (title, count, target, type, tone = '') => `<button type="button" class="card factory-card ${tone}"
        data-factory-tab="${target}" data-factory-type="${type}"><span class="label">${title}</span><strong class="value">${count}</strong></button>`;
      const regular = (title, count, view, status = '') => `<button type="button" class="card factory-card"
        data-factory-view="${view}" data-factory-status="${status}"><span class="label">${title}</span><strong class="value">${count}</strong></button>`;
      const orderCount = n => d.failed.includes('orders') ? '—' : n;
      const equipmentCount = (type, n) => d.failed.includes(type === 'maintenance' ? 'machine-category' : 'equipment-category') || d.failed.includes('archive') || sources.some(([key, group]) => group === type && d.failed.includes(key)) ? '—' : n;
      const mix = [['Em andamento',d.inProgress,'progress'], ['Em HOLD',d.holds,'blocked'], ['Não iniciadas',d.waiting,'waiting']];
      const distribution = d.total ? `<div class="panel"><h3>Distribuição das OPs ativas</h3>
        ${mix.map(([name,n,color]) => `<div class="factory-meter"><span>${name}</span>
          <meter class="${color}" min="0" max="${d.total}" value="${n}" aria-label="${name}"></meter><strong>${n}</strong></div>`).join('')}</div>` : '';
      host.innerHTML = `${missingSources(d)}
        <h3>Produção</h3><div class="cards factory-cards">
          ${regular('OPs ativas', orderCount(d.total), 'orders')}
          ${regular('Em andamento', orderCount(d.inProgress), 'orders', 'Em andamento')}
          ${regular('Não iniciadas', orderCount(d.waiting), 'orders', 'Não iniciada')}
          ${regular('Concluídas', orderCount(d.closed), 'completed')}</div>
        <h3>Problemas e riscos</h3><div class="cards factory-cards">
          ${card('Em HOLD', orderCount(d.holds), 'critical', 'orders', 'critical')}
          ${card('OPs atrasadas', orderCount(by(pending,'orders').filter(p => p.days !== null && p.days < 0).length), 'late', 'orders', 'critical')}
          ${card('Entregas em até 7 dias', orderCount(d.due), 'upcoming', 'orders')}
          ${card('Pendências em aberto', pending.length + (d.failed.length ? '+' : ''), 'all', '')}</div>
        <h3>Documentação, manutenção e qualidade</h3><div class="cards factory-cards">
          ${card('Data Book incompleto', d.docsReady ? by(pending,'documents').length : '—', 'all', 'documents')}
          ${card('Manutenção vencida', equipmentCount('maintenance', by(pending,'maintenance').filter(p => p.days < 0).length), 'late', 'maintenance')}
          ${card('Manutenção em até 7 dias', equipmentCount('maintenance',by(pending,'maintenance').filter(p=>p.days>=0).length),'upcoming','maintenance')}
          ${card('Calibração em até 7 dias', equipmentCount('calibration',by(pending,'calibration').filter(p=>p.days>=0).length),'upcoming','calibration')}
          ${card('Calibração vencida', equipmentCount('calibration', by(pending,'calibration').filter(p => p.days < 0).length), 'late', 'calibration')}</div>
        <div class="panel"><h3>Prioridades do dia</h3>
          ${pending.filter(p => p.critical || (p.days !== null && p.days <= 0)).slice(0,5).map(i=>row(i)).join('') || '<p class="muted">Nenhuma pendência urgente nos dados carregados.</p>'}
          <div class="toolbar"><button type="button" class="btn primary" data-factory-tab="all" data-factory-type="">Abrir Central de Pendências</button>
          <button type="button" class="btn" data-factory-view="labor">Horas e custos</button></div></div>${management(d,effort)}${distribution}`;
      host.querySelectorAll("details[data-metric]").forEach(box=>box.ontoggle=()=>{if(box.open)metricRows(box);});
      updateValidityBanner(pending.filter(p => p.type === 'maintenance' || p.type === 'calibration').length);
    } catch { host.innerHTML = '<p class="factory-warning">Não foi possível carregar o Dashboard. Use Atualizar para tentar novamente.</p>'; }
  }

  let data, tab = 'all', page = 0, includeToday = false;
  function renderPending(reset = false) {
    if (!data) return;
    if (reset) page = 0;
    const type = get('pendenciasType').value, work = get('pendenciasWork').value;
    const search = normalize(get('pendenciasSearch').value.trim());
    const owner = normalize(get('pendingOwner').value.trim()), deadline=get('pendingDeadline').value, state=get('pendingStatus').value;
    const filtered = data.tracked.filter(item => (!owner || normalize(item.owner).includes(owner)) &&
      (!deadline || (item.tracking?.due && item.tracking.due<=deadline)) &&
      (!state || !data.failed.includes('tracking')) && (state==='history' || (state==='repeat' ? item.tracking?.reopenings>0 : state ? (item.tracking?.status || 'open')===state : !item.archivedTracking)) && (!type || item.type === type) && (!work || item.work === work)
      && (!search || (item.searchText ??= normalize([item.reference, item.context, item.owner, item.work, item.title, item.detail, types[item.type]].join(' '))).includes(search)));
    const matches = filtered.filter(item => inTab(item, tab) || (includeToday && tab === 'soon' && item.days === 0));
    const pages = Math.max(1, Math.ceil(matches.length / pageSize));
    page = Math.min(page, pages - 1);
    get('factoryPendingTabs').innerHTML = Object.entries(label).map(([key,title]) =>
      `<button class="btn ${tab === key ? 'primary' : ''}" type="button" aria-pressed="${tab === key}" data-pending-tab="${key}">${title} (${filtered.filter(item => inTab(item,key) || (includeToday && key === 'soon' && item.days === 0)).length})</button>`).join('');
    get('factoryPendingList').innerHTML = missingSources(data) + (matches.slice(page * pageSize, (page + 1) * pageSize).map(i=>row(i,true)).join('')
      || '<p class="muted">Nenhuma pendência para estes filtros.</p>');
    get('factoryPendingPages').innerHTML = pages > 1 ? `<button class="btn" type="button" data-pending-page="-1" ${page === 0 ? 'disabled' : ''}>Anterior</button>
      <span>Página ${page + 1} de ${pages} · ${matches.length} registros</span>
      <button class="btn" type="button" data-pending-page="1" ${page === pages - 1 ? 'disabled' : ''}>Próxima</button>` : '';
  }
  let pendingRequest=0;
  async function pending() {
    const serial=++pendingRequest;
    const host = get('factoryPendingList');
    data = null;
    host.innerHTML = loadingText;
    get('factoryPendingPages').innerHTML = '';
    try { const next=await snapshot(); if(serial!==pendingRequest)return; data=next; renderPending(true); }
    catch { if(serial!==pendingRequest)return; host.innerHTML = '<p class="factory-warning">Não foi possível consultar as pendências. Use Atualizar para tentar novamente.</p>'; }
  }
  async function status() {
    const host = get('factorySystemStatus');
    host.innerHTML = loadingText;
    void backupSettings();
    try {
      const info = await api('/api/system/status');
      const date = value => value ? escape(formatDateTime(value)) : 'Nenhum registrado';
      const update = info.version !== version ? '<p class="factory-warning">A interface e a API estão em versões diferentes. Reinicie o TankFlow; se persistir, atualize a instalação.</p>' : '';
      host.innerHTML = `<dl class="factory-status"><div><dt>Interface</dt><dd>${version}</dd></div>
        <div><dt>API</dt><dd>Operacional · ${escape(info.version)}</dd></div>
        ${'database' in info ? `<div><dt>Banco de dados</dt><dd>${info.database ? 'Conectado' : 'Indisponível'}</dd></div>
        ${info.updatedAt ? `<div><dt>Última atualização local</dt><dd>${date(info.updatedAt)}</dd></div>` : ''}
        <div><dt>Último backup legível</dt><dd>${date(info.lastBackup)}</dd></div>
        <div><dt>Backup automático</dt><dd>${info.backupEnabled ? (info.backupTime ? 'A partir de ' + escape(info.backupTime) : 'Diário, com o TankFlow aberto') : 'Desativado'}</dd></div>` : ''}</dl>
        ${info.lastBackup && info.lastBackupMissingAttachments > 0 ? `<p class="factory-warning">O último backup tem ${Number(info.lastBackupMissingAttachments)} anexo(s) cadastrado(s) ausentes. Confira os arquivos de origem.</p>` : ''}
        ${info.lastBackupFailure ? `<p class="factory-warning">Última falha no backup automático: ${date(info.lastBackupFailure)}.</p>` : ''}${update}`;
    } catch (error) {
      host.innerHTML = `<p class="factory-warning">Não foi possível consultar a API. Confira a conexão e tente novamente. ${escape(error.message)}</p>`;
    }
  }

  const backupForm = get('backupSettings');
  async function backupSettings() {
    if (normalizedRole() !== 'admin') return;
    const message = get('backupSettingsMessage');
    message.textContent = 'Carregando configuração…';
    try {
      const value = await api('/api/admin/backup-settings');
      get('backupDailyAt').value = value.dailyAt;
      get('backupMirrorFolder').value = value.mirrorFolder;
      message.textContent = '';
    } catch (error) { message.textContent = 'Não foi possível carregar a configuração: ' + error.message; }
  }
  backupForm.addEventListener('submit', async event => {
    event.preventDefault();
    const button = backupForm.querySelector('button[type=submit]');
    const message = get('backupSettingsMessage');
    button.disabled = true;
    try {
      const wanted = {dailyAt:get('backupDailyAt').value, mirrorFolder:get('backupMirrorFolder').value.trim()};
      const saved = await api('/api/admin/backup-settings', {method:'PUT', body:JSON.stringify(wanted)});
      get('backupDailyAt').value = saved.dailyAt;
      get('backupMirrorFolder').value = saved.mirrorFolder;
      message.textContent = saved.dailyAt === wanted.dailyAt && saved.mirrorFolder === wanted.mirrorFolder
        ? 'Configuração salva. Verifique o próximo backup em Diagnóstico.'
        : 'Configuração salva, mas outra configuração do servidor prevalece. Confira os valores exibidos.';
    } catch (error) { message.textContent = 'Não foi possível salvar: ' + error.message; }
    finally { button.disabled = false; }
  });

  document.addEventListener('click', event => {
    const button = event.target.closest('button');
    if (!button) return;
    if (button.dataset.follow) {
      const item=data?.tracked.find(i=>i.key===button.dataset.follow);
      if(item)pendingFollowup.edit(item, pending);
    } else if ('factoryTab' in button.dataset) {
      clearTrackingFilters();
      includeToday = button.dataset.factoryTab === 'upcoming';
      tab = includeToday ? 'soon' : button.dataset.factoryTab;
      get('pendenciasType').value = button.dataset.factoryType;
      get('pendenciasWork').value = get('pendenciasSearch').value = '';
      document.querySelector('.nav-btn[data-view=pendencias]').click();
    } else if (button.dataset.pendingTab) {
      tab = button.dataset.pendingTab; includeToday = false; renderPending(true);
    } else if (button.dataset.pendingPage) {
      page += Number(button.dataset.pendingPage); renderPending();
      get('factoryPendingList').scrollIntoView({block:'start'});
    } else if (button.dataset.factoryView) {
      const view = button.dataset.factoryView;
      if (view === 'orders') goOrdersFilter(button.dataset.factoryStatus);
      else document.querySelector(`.nav-btn[data-view="${view}"]`)?.click();
    } else if (button.dataset.factoryOpen) {
      const {factoryOpen:kind,record:id} = button.dataset;
      if (kind === 'orders') { goOrdersFilter(); showOrder(id); }
      else if (kind === 'documents') openDataBookFromOverview(id);
      else jumpToAssetRecord(kind, id);
    }
  });

  function clearTrackingFilters(){for(const id of ['pendingOwner','pendingDeadline','pendingStatus'])get(id).value='';}
  function openOrderTasks(reference) {
    clearTrackingFilters();
    tab = 'all'; includeToday = false;
    get('pendenciasSearch').value = reference;
    get('pendenciasType').value = get('pendenciasWork').value = '';
    document.querySelector('.nav-btn[data-view=pendencias]').click();
  }
  async function refreshValidity() {
    try {
      const {pending} = await snapshot();
      updateValidityBanner(pending.filter(p => p.type === 'maintenance' || p.type === 'calibration').length);
    } catch { /* Dashboard and Pendências show a retry message when their data is unavailable. */ }
  }
  return {clearFilters(){ clearTrackingFilters(); tab='all'; includeToday=false; renderPending(true); }, orderState, refreshValidity, openOrderTasks, dashboard, pending, renderPending, status, firstByParent, documentCoverage, isActive, isFutureStart, keysOf};
})();
