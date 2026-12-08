// Acompanhamento humano é separado do alerta calculado na origem.
const pendingFollowup = (() => {
  const captions = {open:'Aberta', working:'Em tratamento', resolved:'Resolução registrada'};
  const esc = value => String(value ?? '').replace(/[&<>"']/g, c => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));
  const date = value => value ? new Date(value).toLocaleString('pt-BR') : 'Ainda não registrado';
  const endpoint = key => '/api/pending/' + key.split(':').map(encodeURIComponent).join('/');
  function combine(live, summaries) {
    const current = new Map(live.map(i => [i.key,i]));
    const all = [...live];
    for (const entry of summaries) {
      let item = current.get(entry.key);
      if (!item) {
        const [kind,id] = entry.key.split(':');
        const type = kind === 'order' ? 'orders' : kind === 'doc' ? 'documents' : kind === 'machine-maintenance' ? 'maintenance' : 'calibration';
        item = {key:entry.key,id,type,reference:entry.reference,title:'Acompanhamento registrado',days:null,archivedTracking:true};
        all.push(item);
      }
      item.tracking = entry;
      item.owner = entry.owner || item.owner;
    }
    return all;
  }
  function edit(item, refresh) {
    const modal=document.getElementById('modalContent'), t=item.tracking || {}, url=endpoint(item.key);
    const allowed=clientRoleCanWrite(url,'POST');
    modal.innerHTML='<h2>Acompanhamento · '+esc(item.reference)+'</h2><p class="muted">'+
      (item.archivedTracking ? 'Sem alerta correspondente nos dados carregados.' : 'O alerta continua visível enquanto a condição existir na origem.')+
      '</p><p>Primeiro registro: '+esc(date(t.identified))+' · Reaberturas registradas: '+(t.reopenings||0)+'</p>'+
      '<form id="followForm"><fieldset class="follow-fields" '+(allowed?'':'disabled')+'><label>Responsável<input name="owner" maxlength="100"></label>'+
      '<label>Prazo de resolução<input name="due" type="date"></label><label>Situação<select name="status">'+
      Object.entries(captions).map(([k,v])=>'<option value="'+k+'">'+v+'</option>').join('')+'</select></label>'+
      '<label>Observação ou solução<textarea name="note" maxlength="1500"></textarea></label>'+
      '<label>Referência da evidência (documento, laudo ou anexo)<input name="evidence" maxlength="500"></label></fieldset>'+
      (allowed?'<button class="btn primary" type="submit">Salvar acompanhamento</button>':'')+'</form>'+
      '<p role="status" id="followMessage"></p><h3>Histórico</h3><div id="followHistory"></div><button class="btn" id="followMore" hidden>Ver anteriores</button> <button class="btn" id="followClose">Fechar</button>';
    document.getElementById('modal').classList.remove('hidden');
    const form=modal.querySelector('form'), f=form.elements, msg=modal.querySelector('#followMessage');
    f.owner.value=t.owner || item.owner || ''; f.due.value=t.due || ''; f.status.value=t.status || 'open';
    f.evidence.value=t.evidence || '';
    const history=modal.querySelector('#followHistory'), more=modal.querySelector('#followMore');
    let before;
    async function fetchHistory(){
      more.disabled=true;
      try {
        const rows=await api(url+'/history'+(before?'?before='+before:''));
        if (!rows.length && !before) history.textContent='Nenhuma alteração registrada.';
        for(const r of rows){
          const line=document.createElement('p');
          line.textContent=[date(r.at),r.actor,captions[r.status],r.owner && 'Resp.: '+r.owner,r.due && 'Prazo: '+datePt(r.due),r.note,r.evidence && 'Evidência: '+r.evidence].filter(Boolean).join(' · ');
          history.append(line);
        }
        before=rows.at(-1)?.revision; more.hidden=rows.length<50;
      } catch { msg.textContent='Não foi possível consultar o histórico.'; more.hidden=false; }
      finally {more.disabled=false;}
    }
    more.onclick=fetchHistory; void fetchHistory();
    modal.querySelector('#followClose').onclick=closeModal;
    form.onsubmit=async e=>{
      e.preventDefault(); if(!allowed)return;
      if(f.status.value==='resolved' && !f.note.value.trim()){msg.textContent='Descreva a solução antes de registrar.';f.note.focus();return;}
      const btn=form.querySelector('button');btn.disabled=true;
      try {
        await api(url,{method:'POST',body:JSON.stringify({revision:t.revision||0,status:f.status.value,owner:f.owner.value.trim(),due:f.due.value||null,note:f.note.value.trim(),evidence:f.evidence.value.trim()})});
        if(form.isConnected)closeModal(); toast('Acompanhamento salvo.'); await refresh();
      } catch(error){msg.textContent=error.message;}
      finally{btn.disabled=false;}
    };
  }
  return {captions,combine,edit};
})();
