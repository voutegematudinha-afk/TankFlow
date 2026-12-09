// A ficha lê o mesmo roteiro do PCP e grava apontamentos pela sessão do operador.
const floorRoute = (() => {
  const el = (tag, value, cls) => {
    const e=document.createElement(tag); if(value!=null)e.textContent=value; if(cls)e.className=cls; return e;
  };
  function button(label, run) {
    const b=el('button',label,'btn'); b.type='button';
    b.onclick=async()=>{b.disabled=true;try{await run();}catch(e){toast(e.message,false);}finally{b.disabled=false;}};
    return b;
  }
  function field(form,label,kind='text',max) {
    const wrap=el('label',label), input=el(kind==='textarea'?'textarea':'input');
    if(input.tagName==='INPUT')input.type=kind;if(max)input.maxLength=max;
    wrap.append(input); form.append(wrap);return input;
  }
  function number(value){return Number.isFinite(value)?value.toLocaleString('pt-BR',{maximumFractionDigits:2}):'—';}
  function hours(value){return value==null?'Sem registro':number(value)+' h';}
  function sum(rows){return rows.length?rows.reduce((a,b)=>a+b,0):null;}
  function elapsed(from,to){if(!from||!to)return null;const ms=Date.parse(to)-Date.parse(from);return Number.isFinite(ms)&&ms>=0?ms/36e5:null;}
  function day(value){return value?.slice(0,10)||'';}
  function today(){const d=new Date();return [d.getFullYear(),String(d.getMonth()+1).padStart(2,'0'),String(d.getDate()).padStart(2,'0')].join('-');}
  const done=p=>p.status==='Concluído', digital=p=>String(p.id).startsWith('floor-');
  const ratio=(plan,actual)=>plan>0 && actual>0?number(100*plan/actual)+'%':'Sem base comparável';
  async function open(id,expanded) {
    const modal=document.getElementById('modal'), host=document.getElementById('modalContent');
    const pane=el('section',null,'floor-route'); host.replaceChildren(pane);modal.classList.remove('hidden');
    pane.append(button('Fechar',()=>closeModal()),el('p','Consultando a fabricação…'));
    const base='/api/production-orders/'+encodeURIComponent(id)+'/floor';
    try {
      const [data,photos]=await Promise.all([api(base),api('/api/attachments/floor-photo/'+encodeURIComponent(id))]);
      if(!pane.isConnected)return;
      const {steps,timeline}=data, labor=data.labor.filter(r=>r.hours!=null && r.hours!=='' && Number.isFinite(Number(r.hours)));
      const edit=!data.locked && ['admin','operador'].includes(normalizedRole());
      const post=(url,body)=>api(url,{method:'POST',body:JSON.stringify(body)});
      const refresh=step=>open(id,step);
      const fmtDate=s=>s?new Date(s).toLocaleString('pt-BR'):'Sem registro';
      const planned=steps.filter(p=>Number(p.plannedHours)>0);
      const plan=sum(planned.map(p=>Number(p.plannedHours))), worked=sum(labor.map(r=>Number(r.hours)));
      pane.replaceChildren(button('Fechar',()=>closeModal()),el('h2',data.orderNumber+' · Fabricação'));
      pane.append(el('p',steps.filter(done).length+' de '+steps.length+' etapas concluídas'+(data.locked?' · Somente consulta':'')),
        el('p','Horas previstas: '+hours(plan)+' ('+planned.length+'/'+steps.length+' etapas) · Apontadas na OP: '+hours(worked)));
      const comparable=steps.length && steps.every(p=>done(p)&&Number(p.plannedHours)>0&&labor.some(r=>r.stepId===p.id))
        && labor.every(r=>steps.some(p=>p.id===r.stepId));
      pane.append(el('p','Índice da OP (previstas ÷ apontadas): '+(comparable?ratio(plan,worked):'Sem base completa')+'. Compare somente execuções do mesmo processo.','muted'));
      const byId=new Map(steps.map(p=>[p.id,p]));
      for (const p of steps) {
        const card=el('details',null,'panel');card.open=p.id===expanded;
        const name=p.processName||'Processo sem nome', previous=byId.get(p.dependsOn);
        const late=p.plannedEnd && day(p.endedAt||today())>day(p.plannedEnd);
        card.append(el('summary',name+' · '+(p.impediment?'Impedida':done(p)?'Concluída':p.startedAt?'Em andamento':'Pendente')+(late?' · Atrasada':'')));
        const actual=sum(labor.filter(r=>r.stepId===p.id).map(r=>Number(r.hours)));
        const ready=p.dependsOn?(previous?.endedAt && [previous.endedAt,p.createdAt].sort().at(-1)):p.createdAt;
        card.append(el('p','Responsável: '+(p.owner||p.startedBy||'Não informado')+' · Dependência: '+(previous?.processName||'Nenhuma')),
          el('p','Instruções: '+(p.description||'Nenhuma registrada')),el('p','Início: '+fmtDate(p.startedAt)+' · Fim: '+fmtDate(p.endedAt)),
          el('p','Prazo: '+(day(p.plannedEnd)||'Não informado')+' · Previstas: '+hours(p.plannedHours)+' · Apontadas: '+hours(actual)),
          el('p','Tempo decorrido entre início e fim: '+hours(elapsed(p.startedAt,p.endedAt))+' · Espera até iniciar: '+hours(elapsed(ready,p.startedAt))),
          el('p','Índice da etapa: '+(done(p)?ratio(p.plannedHours,actual):'Aguardando conclusão')));
        if(p.impediment)card.append(el('p','Impedimento: '+p.impediment));
        for(const photo of photos.filter(f=>f.category===p.id))
          card.append(button('Foto: '+photo.fileName,()=>previewAttachment(photo.url,photo.fileName,photo.contentType)));
        if(edit && digital(p) && (!done(p)||p.approval!=='Aprovado')){
          const form=el('div',null,'floor-fields');
          const note=!done(p)?field(form,'Observação ou motivo','textarea',1200):null;
          const send=async(action,extra={})=>{await post(base+'/steps/'+p.id+'/entries',{action,revision:p.revision,note:note?.value,...extra});await refresh(p.id);};
          if(done(p))form.append(button('Aprovar etapa',()=>send('approve')));
          else {
            if(!p.startedAt && !p.impediment && (!previous||done(previous)))form.append(button('Iniciar atividade',()=>send('start')));
            if(p.startedAt && !p.impediment){
              const h=field(form,'Horas trabalhadas','number');h.min='0.01';h.max='24';h.step='0.01';
              form.append(button('Registrar horas',()=>{if(!h.value||!h.reportValidity())throw Error('Informe entre 0,01 e 24 horas.');return send('hours',{hours:Number(h.value)});}),
                button('Concluir atividade',async()=>{if(window.confirm('Concluir esta etapa? Confira as horas e fotos antes de concluir.'))await send('finish');}));
            }
            form.append(button('Registrar observação',()=>send('note')),button(p.impediment?'Resolver impedimento':'Informar impedimento',()=>send(p.impediment?'unblock':'block')));
            const file=field(form,'Fotografia da etapa (JPEG ou PNG, até 10 MB)','file');file.accept='image/jpeg,image/png';file.setAttribute('capture','environment');
            form.append(button('Anexar fotografia',async()=>{if(!file.files[0])throw Error('Escolha uma foto.');await uploadFile('floor-photo',id,p.id,file.files[0]);await refresh(p.id);}));
          }
          card.append(form);
        } else if(edit && !digital(p)){
          card.append(el('p','Processo do cadastro anterior. Continue o apontamento na ficha original.','muted'),
            button('Abrir ficha da OP',async()=>{closeModal();document.querySelector('.nav-btn[data-view="orders"]')?.click();await showOrder(id);}));
        }
        pane.append(card);
      }
      if(!steps.length)pane.append(el('p','Esta OP ainda não tem etapas cadastradas.'));
      if(edit){
        const add=el('details',null,'panel'),f=el('form',null,'floor-fields');add.append(el('summary','Adicionar etapa ao roteiro'),f);
        const name=field(f,'Nome da etapa','text',100);name.required=true;
        const owner=field(f,'Responsável','text',100), ins=field(f,'Instruções','textarea',1200), h=field(f,'Horas previstas','number'), end=field(f,'Conclusão prevista','date');
        h.step='0.01';h.min='0.01';h.max='10000';
        const label=el('label','Depende de'),dep=el('select');dep.add(new Option('Nenhuma etapa',''));for(const p of steps.filter(digital))dep.add(new Option(p.processName,p.id));
        label.append(dep);f.append(label);
        const save=el('button','Salvar etapa','btn primary');save.type='submit';f.append(save);
        f.onsubmit=async e=>{e.preventDefault();if(save.disabled)return;save.disabled=true;try{
          const result=await post(base+'/steps',{name:name.value,owner:owner.value,instructions:ins.value,plannedHours:h.value?Number(h.value):null,plannedEnd:end.value||null,dependsOn:dep.value||null});await refresh(result.id);
        }catch(err){toast(err.message,false);}finally{save.disabled=false;}};pane.append(add);
      }
      const performance=el('details',null,'panel');performance.append(el('summary','Histórico de produtividade'));
      for(const p of steps.filter(done).sort((a,b)=>String(b.endedAt).localeCompare(String(a.endedAt)))){
        const n=sum(labor.filter(r=>r.stepId===p.id).map(r=>Number(r.hours)));
        performance.append(el('p',day(p.endedAt)+' · '+(p.processName||'Etapa')+' · Previstas: '+hours(p.plannedHours)+' · Apontadas: '+hours(n)+' · Índice: '+ratio(p.plannedHours,n)));
      }
      const daily=new Map();
      for(const r of labor){const d=day(r.workDate)||'Data não registrada';daily.set(d,(daily.get(d)||0)+Number(r.hours));}
      if(daily.size){performance.append(el('h3','Horas por dia de trabalho'));for(const [date,h] of [...daily].sort((a,b)=>b[0].localeCompare(a[0])))performance.append(el('p',date+' · '+hours(h)));}
      if(data.operations?.length){
        performance.append(el('h3','Operações do PCP'),el('p','Horas-padrão e horas informadas na conclusão da operação. Apresentadas separadamente dos apontamentos de mão de obra.','muted'));
        for(const op of data.operations)performance.append(el('p',op.description+' · Padrão: '+hours(op.standardHours)+' · Realizadas: '+hours(op.actualHours)));
      }
      if(!daily.size&&!steps.some(done)&&!data.operations?.length) performance.append(el('p','Ainda não há histórico para comparar.'));
      pane.append(performance);
      const history=el('details',null,'panel');history.append(el('summary','Histórico da OP · '+timeline.length+' eventos'));
      const list=el('ol');for(const e of timeline)list.append(el('li',fmtDate(e.at)+' · '+e.title+' · '+(e.actor||'Autor não registrado')+(e.detail?' · '+e.detail:'')));
      history.append(list);pane.append(history);
    }catch(e){pane.replaceChildren(el('p','Não foi possível abrir a fabricação: '+e.message),button('Tentar novamente',()=>open(id)),button('Fechar',()=>closeModal()));}
  }
  return {open};
})();
