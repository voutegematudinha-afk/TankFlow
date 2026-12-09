// The server selects, authorizes and executes every analytical tool, including exports.
const poloIntelligence=(()=>{
  const root=()=>document.getElementById('intelRoot'), apiRoot='/api/intelligence';
  let owner=null,turns=[],generation=0,running=false,nextTry=0;
  const session=()=>getSession()?.token;
  function elem(tag,text,cls){const e=document.createElement(tag);if(text!=null)e.textContent=text;if(cls)e.className=cls;return e;}
  function btn(text,action){const b=elem('button',text,'btn');b.type='button';b.onclick=async()=>{b.disabled=true;try{await action();}catch(e){if(session())toast(e.message,false);}finally{b.disabled=false;}};return b;}
  function reset(){generation++;owner=null;turns=[];root()?.replaceChildren();}
  function nav(view){document.querySelector('.nav-btn[data-view="'+view+'"]')?.click();}
  function source(r){
    if(r.kind==='op' && normalizedRole()!=='admin')return btn(r.reference,()=>{const input=root().querySelector('input[name=orderNumber]');if(input){input.value=r.reference;input.focus();toast('Filtro de OP aplicado à próxima consulta.');}});
    if(r.kind==='op')return btn(r.reference,async()=>{nav('orders');await showOrder(r.id);});
    if(['equipment-calibration','machine-maintenance','calibration-equipment'].includes(r.kind))
      return btn(r.reference,()=>openEquipmentDetail(r.kind,r.id,'history'));
    return elem('span',r.reference);
  }
  function card(t){
    const a=t.answer,c=elem('article',null,'panel intel-answer');c.append(elem('small','Pergunta · '+t.question,'muted'),elem('h3',a.title),
      elem('p',a.scope+' · '+new Date(a.at).toLocaleString('pt-BR')),elem('p',a.basis,'muted'),
      elem('strong',a.count===0?'Nenhuma ocorrência encontrada pelos critérios acima.':a.count+' ocorrência(s) · mostrando '+a.rows.length));
    if(a.rows.length){
      const list=elem('ol',null,'intel-results');
      for(const r of a.rows){const row=elem('li');row.append(source(r),elem('p',r.finding),elem('small','Fonte: '+r.source+' · Próximo passo: '+r.recommendation));list.append(row);}c.append(list);
    }
    for(const format of ['pdf','xlsx'])c.append(btn(format==='pdf'?'Baixar PDF atualizado':'Baixar Excel atualizado',async()=>{
      const token=session();const response=await api(apiRoot+'/query',{method:'POST',body:JSON.stringify({question:t.query||t.question,orderNumber:t.orderNumber,format})},'raw');
      const blob=await response.blob();if(!token||token!==session())return;
      const url=URL.createObjectURL(blob),link=elem('a');link.href=url;link.download='POLO-'+a.tool+'.'+format;document.body.append(link);link.click();link.remove();setTimeout(()=>URL.revokeObjectURL(url),30000);
    }));return c;
  }
  const schedules=[['daily','Resumo diário da produção'],['risk','Avisos de prazo'],['pending','Pendências para verificar'],['weekly','Resumo semanal da produção'],['missing','Inconsistências de planejamento']];
  const prefKey=()=> 'tf.intel.routines.v1:'+encodeURIComponent(getSession()?.user||'');
  function prefs(){try{return JSON.parse(localStorage.getItem(prefKey())||'{}')||{};}catch{return {};}}
  function stamp(id){const d=new Date();if(id==='weekly')d.setDate(d.getDate()-((d.getDay()+6)%7));return d.toLocaleDateString('sv-SE');}
  function remember(q,n,a,query=q){turns.unshift({question:q,orderNumber:n,answer:a,query});turns=turns.slice(0,10);}
  async function routines(){
    const token=session();if(!token||running||Date.now()<nextTry)return;
    const key=prefKey(),prefsAtStart=prefs();
    const routine=schedules.find(([id])=>prefsAtStart[id]?.enabled&&prefsAtStart[id]?.last!==stamp(id));if(!routine)return;
    running=true;nextTry=Date.now()+60000;
    try{
      const tools=await api(apiRoot+'/tools');if(token!==session())return;
      const tool=tools.find(t=>t.id===routine[0]);if(!tool)return;
      const a=await api(apiRoot+'/query',{method:'POST',body:JSON.stringify({question:tool.example})});if(token!==session())return;
      const p=prefs();if(!p[tool.id]?.enabled)return;p[tool.id].last=stamp(tool.id);localStorage.setItem(key,JSON.stringify(p));
      if(owner!==token){reset();owner=token;}remember(tool.example,null,a);toast('POLO Intelligence: '+tool.title+' disponível.');
      if(document.getElementById('view-intelligence')?.classList.contains('active'))root()?.querySelector('.intel-answers')?.replaceChildren(...turns.map(card));
    }catch(e){if(token===session())toast('Rotina POLO não concluída: '+e.message,false);nextTry=Date.now()+15*60000;}
    finally{running=false;}
  }
  setInterval(()=>{if(!document.hidden)void routines();},60000);
  async function open(){
    const token=session(),host=root();if(!host||!token)return;
    if(owner!==token){reset();owner=token;}
    const version=++generation;const live=()=>token===session()&&version===generation;
    host.replaceChildren(elem('p','Consultando ferramentas do seu perfil…'));
    try{
      const [tools,history]=await Promise.all([api(apiRoot+'/tools'),api(apiRoot+'/history')]);if(!live())return;
      const form=elem('form',null,'panel intel-form'),ql=elem('label','Pergunta'),q=elem('textarea');q.required=true;q.maxLength=350;q.rows=2;q.placeholder='Ex.: quais OPs estão atrasadas?';ql.append(q);
      const ol=elem('label','Número exato da OP (opcional)'),order=elem('input');order.name='orderNumber';order.maxLength=50;ol.append(order);
      const run=elem('button','Consultar dados','btn primary');run.type='submit';const status=elem('p','','muted');status.setAttribute('role','status');form.append(ql,ol,run,status);
      const options=elem('details',null,'panel'),historyBox=elem('details',null,'panel'),auto=elem('details',null,'panel'),answers=elem('section',null,'intel-answers');
      options.append(elem('summary','Consultas e relatórios disponíveis ('+tools.length+')'));
      for(const t of tools)options.append(btn(t.title,()=>{q.value=t.example;form.requestSubmit();}));
      historyBox.append(elem('summary','Consultas recentes deste usuário'));const hist=elem('div');historyBox.append(hist);
      function drawHistory(rows){hist.replaceChildren();for(const h of rows){const t=tools.find(t=>t.id===h.tool);if(t)hist.append(btn(new Date(h.at).toLocaleString('pt-BR')+' · '+t.title,()=>{q.value=t.example;q.focus();}));}if(!rows.length)hist.append(elem('p','Sem consultas anteriores.'));}
      drawHistory(history);
      auto.append(elem('summary','Rotinas automáticas neste computador'),elem('p','Executam enquanto o aplicativo está aberto, visível e com sessão ativa. São consultas; não alteram a produção.'));
      const p=prefs();
      for(const [id,title] of schedules.filter(([id])=>tools.some(t=>t.id===id))){const label=elem('label'),check=elem('input');check.type='checkbox';check.checked=p[id]?.enabled===true;
        check.onchange=()=>{if(!live())return;const data=prefs();data[id]={...data[id],enabled:check.checked};localStorage.setItem(prefKey(),JSON.stringify(data));if(check.checked)void routines();};label.append(check,document.createTextNode(title));auto.append(label);}
      const draw=()=>answers.replaceChildren(...turns.map(card));draw();
      form.onsubmit=async e=>{e.preventDefault();if(run.disabled||!q.value.trim())return;
        const question=q.value.trim();let n=order.value.trim()||null,query=question;
        // Explicit follow-up: reuse only the last authorized tool, never its facts.
        const follow=/^(?:e\s+)?(?:para|na|da)\s+(?:a\s+)?(OP[-_/][\p{L}\p{N}_/-]+)\s*\??$/iu.exec(question);
        if(follow&&turns.length){query=tools.find(t=>t.id===turns[0].answer.tool)?.example||question;n=follow[1];order.value=n;}
        run.disabled=true;status.textContent='Consultando registros…';
        try{const a=await api(apiRoot+'/query',{method:'POST',body:JSON.stringify({question:query,orderNumber:n})});if(!live())return;remember(question,n,a,query);draw();status.textContent='Consulta concluída.';const recent=await api(apiRoot+'/history');if(live())drawHistory(recent);}
        catch(err){if(live())status.textContent=err.message;}finally{run.disabled=false;}
      };
      host.replaceChildren(elem('h2','POLO Intelligence'),elem('p','Análise industrial local · dados da instalação · somente consulta','muted'),form,options,answers,historyBox,auto,
        btn('Limpar conversa desta sessão',()=>{turns=[];draw();q.value='';order.value='';status.textContent='Conversa limpa. O registro técnico é preservado.';}));
      if(normalizedRole()==='admin')host.append(btn('Consultar auditoria técnica',async()=>{const log=await api(apiRoot+'/audit');if(!live())return;
        const list=elem('ol');for(const l of log)list.append(elem('li',new Date(l.at).toLocaleString('pt-BR')+' · '+l.actor+' · '+l.tool+' · '+l.format+' · '+l.outcome+' · '+l.milliseconds+' ms'));
        host.querySelector('.intel-audit')?.remove();list.className='intel-audit';host.append(list);}));
    }catch(err){if(live())host.replaceChildren(elem('p',err.message),btn('Tentar novamente',open));}
  }
  return {open,reset};
})();
