const API = window.location.origin;

/* Preserve expanded OP cards when a section refreshes after attachments or record creation. */
function captureExpandedOrderCards(host){if(!host)return[];return Array.from(host.querySelectorAll('details[open]')).map(d=>d.querySelector('summary')?.textContent?.trim()).filter(Boolean);}
function restoreExpandedOrderCards(host,titles){if(!host||!titles?.length)return;const wanted=new Set(titles);host.querySelectorAll('details').forEach(d=>{const title=d.querySelector('summary')?.textContent?.trim();if(title&&wanted.has(title))d.open=true;});}
/* ===== UX enhancements ===== */
const TF_AUTH_KEY='tankflow_session_v1';
const TF_DB_TEMPLATES_KEY='tankflow_db_templates_v1';

function setLoading(on){const el=document.getElementById('globalLoading');if(el)el.classList.toggle('show',!!on);}
function toggleSidebar(force){const sb=document.querySelector('.sidebar');const bd=document.getElementById('sidebarBackdrop');if(!sb)return;const open=typeof force==='boolean'?force:!sb.classList.contains('open');sb.classList.toggle('open',open);bd?.classList.toggle('show',open);}
function modalConfirm(message,title='Confirmar'){return new Promise(resolve=>{const mc=document.getElementById('modalContent');const modal=document.getElementById('modal');if(!mc||!modal){resolve(window.confirm(message));return;}mc.innerHTML=`<h2>${title}</h2><p style="margin:12px 0;line-height:1.5">${message}</p><div class="form-actions"><button class="btn" id="mc-cancel">Cancelar</button><button class="btn danger" id="mc-ok">Confirmar</button></div>`;modal.classList.remove('hidden');const done=v=>{modal.classList.add('hidden');resolve(v);};document.getElementById('mc-cancel').onclick=()=>done(false);document.getElementById('mc-ok').onclick=()=>done(true);});}
function modalPrompt(message,defaultValue=''){return new Promise(resolve=>{const mc=document.getElementById('modalContent');const modal=document.getElementById('modal');if(!mc||!modal){resolve(window.prompt(message,defaultValue));return;}mc.innerHTML=`<h2>Informação</h2><p style="margin-bottom:10px">${message}</p><div class="form-group"><input id="modal-prompt-input" value="${(defaultValue||'').replace(/"/g,'&quot;')}" /></div><div class="form-actions"><button class="btn" id="mp-cancel">Cancelar</button><button class="btn primary" id="mp-ok">OK</button></div>`;modal.classList.remove('hidden');const done=v=>{modal.classList.add('hidden');resolve(v);};document.getElementById('mp-cancel').onclick=()=>done(null);document.getElementById('mp-ok').onclick=()=>done(document.getElementById('modal-prompt-input')?.value??'');document.getElementById('modal-prompt-input')?.focus();});}
function emptyState(title,subtitle){return `<div class="empty-state"><strong>${title||''}</strong>${subtitle||''}</div>`;}
function closeModal(){document.getElementById('modal')?.classList.add('hidden');document.getElementById('modalContent')?.classList.remove('modal-preview');}

function getSession(){try{return JSON.parse(localStorage.getItem(TF_AUTH_KEY)||'null');}catch{return null;}}
function setSession(s){localStorage.setItem(TF_AUTH_KEY,JSON.stringify(s));}
function clearSession(){localStorage.removeItem(TF_AUTH_KEY);}
function normalizedRole(){const s=getSession()||{};const r=String(s.role||'').trim().toLowerCase();if(['admin','administrador','administrator'].includes(r))return 'admin';if(['qualidade','quality','qa','qc','qms','quality manager','qualitymanager','quality control','qualitycontrol','quality assurance','qualityassurance'].includes(r))return 'qualidade';if(['operador','operator','produção','producao'].includes(r))return 'operador';return 'leitura';}
function isReadonly(){return normalizedRole()==='leitura';}
function filterSectionLists(listId,query){
  const q=String(query||'').toLowerCase().trim();
  const host=document.getElementById(listId);
  if(!host)return;
  host.querySelectorAll('.list-item, details.list-item, details.asset-record').forEach(el=>{
    const text=(el.getAttribute('data-search')||el.textContent||'').toLowerCase();
    el.style.display=!q||text.includes(q)?'':'none';
  });
}

function roleLabel(role){const r=String(role||'').trim().toLowerCase();const map={admin:'Admin',administrador:'Admin',qualidade:'Qualidade',quality:'Qualidade',operador:'Operador',operator:'Operador',producao:'Operador',"produção":"Operador",leitura:'Somente leitura',"somente leitura":"Somente leitura",readonly:'Somente leitura','read-only':'Somente leitura'};return map[r]||'Somente leitura';}

function clientRoleCanWrite(path,method){
  if(!['POST','PUT','PATCH','DELETE'].includes(String(method||'GET').toUpperCase()))return true;
  const role=normalizedRole();if(role==='admin')return true;if(role==='leitura')return false;
  const p=String(path||'').toLowerCase();
  if(role==='qualidade'){
    if(p.startsWith('/api/inspections')||p.startsWith('/api/quality')||(p.includes('/databook')&&p.startsWith('/api/production-orders'))||p.endsWith('/reset-rework'))return true;
    if(p.startsWith('/api/custom-records/')){const type=p.split('/')[3]||'';return ['inspection','inspections','quality','quality-record','databook','databook-model','procedure'].includes(type);}
    if(p.startsWith('/api/attachments/')){const type=p.split('/')[3]||'';return ['inspection','databook','data-book','quality','procedure'].includes(type);}
    return false;
  }
  if(role==='operador'){
    if(p==='/api/production-orders'||(p.startsWith('/api/production-orders/')&&!p.includes('/databook')&&!p.endsWith('/reset-rework')))return true;
    if(p.startsWith('/api/custom-records/')){const type=p.split('/')[3]||'';return ['order-meta','order-process','order-labor','order-material','order-welder','order-operation','order-material-issue','material-issue','section-hidden'].includes(type);}
    if(p.startsWith('/api/attachments/')){const type=p.split('/')[3]||'';return ['material','order-welder','lp-report'].includes(type);}
    if(p.startsWith('/api/welding/welders'))return true;
    return false;
  }
  return false;
}
function assertCanWrite(){if(normalizedRole()==='leitura'){if(typeof toast==='function')toast('Perfil somente leitura: alterações bloqueadas.',false);return false;}return true;}

async function logAudit(action,orderId,detail){
  try{
    const s=(typeof getSession==='function'&&getSession())||{};
    if(typeof api!=='function')return;
    await api('/api/custom-records/audit-log',{method:'POST',body:JSON.stringify({
      id:crypto.randomUUID(),
      parentId:orderId||'system',
      action:action||'evento',
      detail:detail||'',
      user:s.user||'anon',
      role:s.role||'',
      at:new Date().toISOString()
    })});
  }catch(e){console.warn('audit',e);}
}

function requireAuth(){const s=getSession();if(!s){document.getElementById('loginGate')?.classList.remove('hidden');return false;}document.getElementById('loginGate')?.classList.add('hidden');const chip=document.getElementById('userChip');if(chip)chip.innerHTML=`<strong>${escapeAssetText(s.user||'')}</strong> · ${roleLabel(s.role)}`;const side=document.getElementById('sidebarUser');if(side)side.textContent=`${s.user} (${roleLabel(s.role)})`;document.querySelectorAll('.admin-only').forEach(n=>n.classList.toggle('hidden',normalizedRole()!=='admin'));applyReadonlyMode(isReadonly());return true;}

function openChangePassword(){
  if(isReadonly()){toast('Modo leitura: troca de senha do auditor não é necessária por aqui.',false);return;}
  const s=getSession();
  document.getElementById('modalContent').innerHTML=`
    <h2>Alterar senha</h2>
    <p class="muted">Usuário: <strong>${s?.user||''}</strong></p>
    <div class="form-group"><label>Senha atual</label><input type="password" id="cp-current" autocomplete="off" /></div>
    <div class="form-group"><label>Nova senha</label><input type="password" id="cp-new" autocomplete="off" /></div>
    <div class="form-group"><label>Confirmar nova senha</label><input type="password" id="cp-new2" autocomplete="off" /></div>
    <div class="form-actions">
      <button class="btn" onclick="closeModal()">Cancelar</button>
      <button class="btn primary" onclick="submitChangePassword()">Salvar senha</button>
    </div>`;
  document.getElementById('modal').classList.remove('hidden');
}
async function submitChangePassword(){
  const s=getSession();
  const currentPassword=document.getElementById('cp-current')?.value||'';
  const newPassword=document.getElementById('cp-new')?.value||'';
  const new2=document.getElementById('cp-new2')?.value||'';
  if(!currentPassword||!newPassword){toast('Preencha todos os campos',false);return;}
  if(newPassword!==new2){toast('A confirmação não confere',false);return;}
  if(newPassword.length<6){toast('Nova senha: mínimo 6 caracteres',false);return;}
  try{
    setLoading(true);
    const res=await fetch(API+'/api/auth/change-password',{method:'POST',headers:{'Content-Type':'application/json','X-TankFlow-Session':s.token||''},body:JSON.stringify({username:s.user,currentPassword,newPassword})});
    const data=await res.json().catch(()=>({}));
    if(!res.ok){toast(data.message||'Não foi possível alterar a senha',false);return;}
    // update local fallback list is not persisted in JS; API is source of truth
    closeModal();
    clearSession();document.getElementById('loginGate')?.classList.remove('hidden');document.getElementById('loginUser').value=s.user||'';document.getElementById('loginPass').value='';
    toast('Senha alterada. Entre novamente com a nova senha.');
  }catch(e){toast(e.message||String(e),false);}
  finally{setLoading(false);}
}

function doLogin(){
  const user=(document.getElementById('loginUser')?.value||'').trim();
  const pass=(document.getElementById('loginPass')?.value||'');
  const err=document.getElementById('loginError');
  if(!user){if(err)err.textContent='Informe o usuário.';return;}
  if(!pass){if(err)err.textContent='Informe a senha.';return;}
  (async()=>{
    try{
      setLoading(true);
      const res=await fetch(API+'/api/auth/login',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify({username:user,password:pass})});
      const raw=await res.text();let data={};try{data=JSON.parse(raw);}catch{data={message:raw};}
      if(!res.ok){if(err)err.textContent=data.message||(res.status===401?'Usuário ou senha inválidos.':res.status===429?'Muitas tentativas de login. Aguarde alguns minutos.':'Erro ao entrar (código '+res.status+').');return;}
      const role=data.role||'Admin';
      setSession({user:data.user||user,role,token:data.token||'',at:new Date().toISOString()});
      if(err)err.textContent='';
      applyReadonlyMode(role==='Leitura');
      requireAuth();
      toast('Bem-vindo, '+(data.user||user));
      if(typeof refreshAll==='function')refreshAll();
    }catch(e){if(err)err.textContent='Falha ao autenticar: '+(e.message||e);}
    finally{setLoading(false);}
  })();
}
async function logoutTankFlow(){
  const current=getSession()||{};if(current.token){try{await fetch(API+'/api/auth/logout',{method:'POST',headers:{'X-TankFlow-Session':current.token}});}catch(_){}}
  clearSession();
  document.getElementById('loginGate')?.classList.remove('hidden');
  document.body.classList.remove('readonly-mode');
  const chip=document.getElementById('userChip');if(chip)chip.textContent='';
  const side=document.getElementById('sidebarUser');if(side)side.textContent='';
  const user=document.getElementById('loginUser');if(user)user.value='';
  const pass=document.getElementById('loginPass');if(pass)pass.value='';
  location.reload();
}

async function previewAttachment(url,fileName,contentType){
  if(!url){toast('Arquivo sem URL',false);return;}
  try{
    const session=(typeof getSession==='function'&&getSession())||{};
    const response=await fetch(url,{headers:session.token?{'X-TankFlow-Session':session.token}:{}});
    if(!response.ok)throw new Error(response.status===401?'Sessão expirada. Faça login novamente.':response.status===403?'Acesso negado ao anexo.':`Erro ${response.status} ao carregar anexo.`);
    const blob=await response.blob(), blobUrl=URL.createObjectURL(blob);
    window._tankflowPreviewBlobUrl=blobUrl;
    const name=(fileName||url.split('/').pop()||'arquivo').toLowerCase();
    const ct=(contentType||blob.type||'').toLowerCase();
    const isImg=/\.(png|jpe?g|gif|webp|bmp)$/i.test(name)||ct.startsWith('image/');
    const isPdf=/\.pdf$/i.test(name)||ct.includes('pdf');
    window._previewZoom=1;
    let body='';
    if(isPdf){
      body=`<div class="preview-toolbar"><button class="btn sm" onclick="previewZoom(-0.1)">−</button><span id="previewZoomLabel">100%</span><button class="btn sm" onclick="previewZoom(0.1)">+</button><button class="btn sm" onclick="previewZoom(0,true)">Ajustar</button><a class="btn sm" href="${blobUrl}" target="_blank" rel="noopener">Abrir em nova aba</a><a class="btn sm" href="${blobUrl}" download="${escapeAssetText(fileName||'documento.pdf')}">Baixar</a></div><div class="preview-stage"><iframe id="previewFrame" src="${blobUrl}#toolbar=1&zoom=100" title="PDF" style="width:100%;height:100%;border:0;background:#fff;transform:scale(1);transform-origin:top left"></iframe></div>`;
    }else if(isImg){
      body=`<div class="preview-toolbar"><button class="btn sm" onclick="previewZoom(-0.15)">−</button><span id="previewZoomLabel">100%</span><button class="btn sm" onclick="previewZoom(0.15)">+</button><button class="btn sm" onclick="previewZoom(0,true)">Ajustar</button><a class="btn sm" href="${blobUrl}" target="_blank" rel="noopener">Abrir em nova aba</a><a class="btn sm" href="${blobUrl}" download="${escapeAssetText(fileName||'imagem')}">Baixar</a></div><div class="preview-stage preview-stage-img"><img id="previewImg" src="${blobUrl}" alt="" style="max-width:100%;max-height:100%" /></div>`;
    }else{
      body=`<p class="muted">Pré-visualização não disponível para este tipo.</p><div class="form-actions"><a class="btn primary" href="${blobUrl}" download="${escapeAssetText(fileName||'anexo')}">Baixar arquivo</a></div>`;
    }
    document.getElementById('modalContent').innerHTML=`<h2>Visualizar: ${escapeAssetText(fileName||'anexo')}</h2>${body}<div class="form-actions" style="margin-top:12px"><button class="btn" onclick="closeModal()">Fechar</button></div>`;
    document.getElementById('modalContent')?.classList.add('modal-preview');
    document.getElementById('modal')?.classList.remove('hidden');
  }catch(e){toast(e.message||'Falha ao carregar anexo',false);}
}

function enhanceAttachmentLinks(root){
  const host=typeof root==='string'?document.getElementById(root):(root||document.querySelector('.view.active'));
  if(!host)return;
  host.querySelectorAll('a[href]').forEach(a=>{
    if(a.dataset.previewBound)return;
    const href=a.getAttribute('href')||'';
    const name=(a.textContent||href).trim();
    if(/\.(png|jpe?g|gif|webp|bmp|pdf)(\?|$)/i.test(href)||/\.(png|jpe?g|gif|webp|bmp|pdf)$/i.test(name)){
      a.dataset.previewBound='1';
      a.addEventListener('click',e=>{e.preventDefault();previewAttachment(href,name,'');});
    }
  });
}
function applyReadonlyMode(on){
  document.body.classList.toggle('readonly-mode',!!on);
  const b=document.getElementById('readonlyBanner');
  if(b)b.style.display=on?'block':'none';
  const changeBtn=document.getElementById('btnChangePassword');
  if(changeBtn)changeBtn.style.display=on?'none':'inline-flex';
}

function previewZoom(delta,reset){
  if(reset)_previewZoom=1;else _previewZoom=Math.min(4,Math.max(0.25,_previewZoom+(delta||0)));
  const label=document.getElementById('previewZoomLabel');if(label)label.textContent=Math.round(_previewZoom*100)+'%';
  const img=document.getElementById('previewImg');
  if(img){img.style.transform=`scale(${_previewZoom})`;img.style.transformOrigin='center center';img.style.maxWidth=_previewZoom===1?'100%':'none';img.style.maxHeight=_previewZoom===1?'100%':'none';}
  const frame=document.getElementById('previewFrame');
  if(frame){frame.style.transform=`scale(${_previewZoom})`;frame.style.transformOrigin='top left';frame.style.width=`${100/_previewZoom}%`;frame.style.height=`${100/_previewZoom}%`;frame.style.maxWidth='none';}
}

function enhanceAttachmentLinks(root){
  const host=typeof root==='string'?document.getElementById(root):root;
  if(!host)return;
  host.querySelectorAll('a[href*="/uploads/"],a[href*="/api/"]').forEach(a=>{
    if(a.dataset.previewBound)return;
    const href=a.getAttribute('href');if(!href||href==='#')return;
    const name=a.textContent.trim()||href.split('/').pop();
    if(/\.(png|jpe?g|gif|webp|bmp|pdf)$/i.test(name)||/\.(png|jpe?g|gif|webp|bmp|pdf)(\?|$)/i.test(href)){
      a.dataset.previewBound='1';
      a.addEventListener('click',(e)=>{e.preventDefault();previewAttachment(href,name,'');});
      a.title=(a.title||'')+' (clique para visualizar)';
    }
  });
}
function filterOrdersTable(){const q=(document.getElementById('ordersSearch')?.value||'').toLowerCase().trim();const st=document.getElementById('ordersStatusFilter')?.value||'',work=document.getElementById('ordersWorkFilter')?.value||'';document.querySelectorAll('#ordersTable tr').forEach(tr=>{const text=tr.textContent.toLowerCase();const statusCell=tr.querySelector('td:nth-child(8)')?.textContent||'';const workCell=tr.querySelector('td:nth-child(2)')?.textContent.trim()||'';const matchQ=!q||text.includes(q);const matchS=!st||statusCell.includes(st);const matchW=!work||workCell===work;tr.style.display=matchQ&&matchS&&matchW?'':'none';});}
async function exportOrdersCsv(){try{setLoading(true);const orders=await api('/api/production-orders');const rows=[['OP','Obra','Cliente','OC','Produto','Inicio','Fim','Status']];for(const o of orders){const today=new Date(new Date().toDateString());const start=o.dateStart?new Date(o.dateStart+'T00:00:00'):null;const end=o.dateEnd?new Date(o.dateEnd+'T00:00:00'):null;let st='Em andamento';if(o.status==='Completed')st='Concluída';else if(start&&start>today)st='Não iniciada';else if(end&&end<today)st='Atrasada';rows.push([o.orderNumber||'',o.projectWork||'',o.customerName||'',o.purchaseOrder||'',o.productDescription||o.productCode||'',o.dateStart||'',o.dateEnd||'',st]);}const csv=rows.map(r=>r.map(c=>`"${String(c).replace(/"/g,'""')}"`).join(';')).join('\n');const blob=new Blob(['\ufeff'+csv],{type:'text/csv;charset=utf-8;'});const url=URL.createObjectURL(blob);const a=document.createElement('a');a.href=url;a.download=`TankFlow_OPs_${new Date().toISOString().slice(0,10)}.csv`;a.click();URL.revokeObjectURL(url);toast('CSV exportado');logAudit('export_csv',null,'Lista de OPs');}catch(e){toast(e.message,false);}finally{setLoading(false);}}
async function backupDatabase(){try{setLoading(true);const session=getSession()||{};const res=await fetch('/api/backup/create',{method:'POST',headers:{'X-TankFlow-Session':session.token||''}});if(!res.ok)throw new Error(await res.text()||'Falha ao criar backup');const blob=await res.blob();const url=URL.createObjectURL(blob);const a=document.createElement('a');a.href=url;a.download=(res.headers.get('Content-Disposition')||'').split('filename=')[1]?.replaceAll('"','')||`TankFlow_backup_${new Date().toISOString().slice(0,10)}.zip`;a.click();setTimeout(()=>URL.revokeObjectURL(url),1200);toast('Backup completo (banco + anexos) criado');}catch(e){toast(e.message,false);}finally{setLoading(false);}}
async function openBackupManager(){try{setLoading(true);const backups=await api('/api/backup/list');const host=document.getElementById('modalContent');if(!host)return;host.innerHTML=`<h2>Backups do TankFlow</h2><p class="muted">Backups gerados pelo TankFlow incluem o banco e os arquivos anexos.</p><div class="list">${(backups||[]).map(b=>`<div class="list-item"><div><strong>${escapeAssetText(b.name)}</strong><span>${(b.size/1048576).toFixed(2)} MB · ${formatDateTime(b.createdAt)}</span></div><button class="btn sm" onclick="downloadTankFlowBackup('${encodeURIComponent(b.name)}')">Baixar</button></div>`).join('')||emptyState('Nenhum backup salvo','Crie um backup usando o botão Backup.')}</div><div class="form-actions"><button class="btn" onclick="document.getElementById('backupRestoreFile').click()">Restaurar arquivo ZIP ou DB</button><button class="btn primary" onclick="closeModal()">Fechar</button></div>`;document.getElementById('modal')?.classList.remove('hidden');}catch(e){toast(e.message||'Erro ao listar backups',false);}finally{setLoading(false);}}
async function downloadTankFlowBackup(encodedName){try{const session=getSession()||{};const name=decodeURIComponent(encodedName);const res=await fetch('/api/backup/download/'+encodeURIComponent(name),{headers:{'X-TankFlow-Session':session.token||''}});if(!res.ok)throw new Error(await res.text()||'Falha ao baixar backup');const blob=await res.blob();const url=URL.createObjectURL(blob);const a=document.createElement('a');a.href=url;a.download=name;a.click();setTimeout(()=>URL.revokeObjectURL(url),1200);}catch(e){toast(e.message,false);}}
async function restoreBackupFile(input){const file=input?.files?.[0];if(!file)return;try{const confirmed=await modalConfirm(`Restaurar ${file.name}? Os dados atuais serão substituídos. Um backup de segurança será criado antes da restauração.`);if(!confirmed)return;setLoading(true);const session=getSession()||{};const form=new FormData();form.append('backup',file);const res=await fetch('/api/backup/restore',{method:'POST',headers:{'X-TankFlow-Session':session.token||''},body:form});if(!res.ok)throw new Error(await res.text()||'Falha na restauração');const result=await res.json();await modalConfirm(result.message||'Restauração concluída. Recarregue o sistema.');location.reload();}catch(e){toast(e.message||'Erro ao restaurar backup',false);}finally{setLoading(false);if(input)input.value='';}}
function saveDataBookTemplate(name,keys){const all=JSON.parse(localStorage.getItem(TF_DB_TEMPLATES_KEY)||'{}');all[name]=keys;localStorage.setItem(TF_DB_TEMPLATES_KEY,JSON.stringify(all));}
function listDataBookTemplates(){try{return JSON.parse(localStorage.getItem(TF_DB_TEMPLATES_KEY)||'{}');}catch{return {};}}
function deleteDataBookTemplate(name){const all=listDataBookTemplates();delete all[name];localStorage.setItem(TF_DB_TEMPLATES_KEY,JSON.stringify(all));}
async function getOrderDataBookModel(orderId){try{const rows=await api('/api/custom-records/databook-model?parentId='+encodeURIComponent(orderId));if(!rows||!rows.length)return {name:'padrao',keys:dataBookDocCategories.map(c=>c.key)};const r=rows[0];const keys=Array.isArray(r.keys)?r.keys:(typeof r.keys==='string'?JSON.parse(r.keys||'[]'):dataBookDocCategories.map(c=>c.key));return {id:r.id||r.Id,name:r.name||'padrao',keys:keys&&keys.length?keys:dataBookDocCategories.map(c=>c.key)};}catch{return {name:'padrao',keys:dataBookDocCategories.map(c=>c.key)};}}
async function setOrderDataBookModel(orderId,name,keys){const existing=await api('/api/custom-records/databook-model?parentId='+encodeURIComponent(orderId));const id=(existing&&existing[0]&&(existing[0].id||existing[0].Id))||crypto.randomUUID();await api('/api/custom-records/databook-model',{method:'POST',body:JSON.stringify({id,parentId:orderId,name,keys})});}

function updateValidityBanner(count){const b=document.getElementById('validityBanner');const t=document.getElementById('validityBannerText');if(!b)return;if(count>0){b.classList.add('show');if(t)t.textContent=`${count} validade(s) vencendo em até 7 dias ou já vencida(s). Verifique o Dashboard.`;}else b.classList.remove('show');}
/* wrap api with light loading for mutations */
const _apiOriginal=null;

document.querySelectorAll('.nav-btn').forEach(btn => btn.addEventListener('click', () => {toggleSidebar(false);
  if(opBoardRefreshTimer){clearInterval(opBoardRefreshTimer);opBoardRefreshTimer=null;}
  document.querySelectorAll('.nav-btn').forEach(b => b.classList.remove('active'));
  document.querySelectorAll('.view').forEach(v => v.classList.remove('active'));
  btn.classList.add('active');
  const view = btn.dataset.view;
  document.getElementById(`view-${view}`).classList.add('active');
  document.getElementById('pageTitle').textContent = btn.textContent;
  loadView(view);
  if(view==='opimage')opBoardRefreshTimer=setInterval(loadOpImageBoard,30000);
}));
function toast(msg, ok = true) { const t=document.getElementById('toast');t.textContent=msg;t.className=`toast ${ok?'ok':'err'}`;setTimeout(()=>t.classList.add('hidden'),3500); }
async function api(path,options={}) {
const mth=String((options&&options.method)||'GET').toUpperCase();if(!clientRoleCanWrite(path,mth)){toast('Seu perfil não possui permissão para esta alteração.',false);throw new Error('Permissão insuficiente');}
 const session=getSession()||{};const headers={'Content-Type':'application/json',...(options.headers||{})};if(session.token)headers['X-TankFlow-Session']=session.token;const res=await fetch(`${API}${path}`,{...options,headers});if(res.status===401&&path!=='/api/auth/login'){clearSession();document.getElementById('loginGate')?.classList.remove('hidden');}if(!res.ok){const raw=await res.text();let msg=raw||res.statusText;try{const j=JSON.parse(raw);msg=j.message||j.Message||j.title||raw;}catch{}throw new Error(`${res.status}: ${msg}`);}if(res.status===204)return null;return res.json(); }
function badge(status){return `<span class="badge ${status}">${status}</span>`;}
function datePt(date){return date?new Date(String(date).length===10?date+'T00:00:00':date).toLocaleDateString('pt-BR'):'—';}
function isNotStarted(o){const today=new Date(new Date().toDateString());const start=o.dateStart?new Date(o.dateStart+'T00:00:00'):null;return !!(start&&!Number.isNaN(start.getTime())&&start>today);}
async function startProductionOrder(id){try{const metas=await api('/api/custom-records/order-meta?parentId='+encodeURIComponent(id));const today=new Date().toISOString().slice(0,10);if(metas&&metas.length){const m=metas[0];const body={id:m.id||m.Id||crypto.randomUUID(),parentId:id,dateStart:today,dateEnd:m.dateEnd||m.DateEnd||today,purchaseOrder:m.purchaseOrder||m.PurchaseOrder||'',responsible:m.responsible||m.Responsible||'',projectWork:m.projectWork||m.ProjectWork||''};await api('/api/custom-records/order-meta',{method:'POST',body:JSON.stringify(body)});}else{await api('/api/custom-records/order-meta',{method:'POST',body:JSON.stringify({id:crypto.randomUUID(),parentId:id,dateStart:today,dateEnd:today})});}toast('OP iniciada — status atualizado para Em andamento');logAudit('op_iniciada',id,'Data início = hoje');loadOrders();loadDashboard();if(typeof loadOpImageBoard==='function')loadOpImageBoard();}catch(e){toast(e.message||'Erro ao iniciar OP',false);}}

function formatDateTime(value){if(!value)return '—';const d=new Date(value);return Number.isNaN(d.getTime())?'—':d.toLocaleString('pt-BR');}
function localDateKey(date=new Date()){const y=date.getFullYear(),m=String(date.getMonth()+1).padStart(2,'0'),d=String(date.getDate()).padStart(2,'0');return `${y}-${m}-${d}`;}
function daysBetweenDateKeys(fromKey,toKey){const a=Date.parse(`${fromKey}T00:00:00Z`),b=Date.parse(`${toKey}T00:00:00Z`);return Math.round((b-a)/86400000);}
function validityAlertStatus(days){if(days<0)return `Vencido há ${Math.abs(days)} ${Math.abs(days)===1?'dia':'dias'}`;if(days===0)return 'Vence hoje';if(days===1)return 'Vence amanhã';return `Próximo do vencimento · faltam ${days} dias`;}
async function loadValidityAlerts(){
  const host=document.getElementById('dashValidityAlerts');const count=document.getElementById('validityAlertCount');if(!host)return;
  const sources=[
    {type:'calibration-equipment',label:'Calibração de máquina de solda',view:'calibration'},
    {type:'machine-maintenance',label:'Manutenção de máquina',view:'maintenance'},
    {type:'equipment-calibration',label:'Calibração de equipamento',view:'equipment-calibration'}
  ];
  try{
    const today=localDateKey();const [recordsByType,archives]=await Promise.all([Promise.all(sources.map(async s=>({source:s,records:await api(`/api/custom-records/${s.type}`).catch(e=>{console.warn('Validades: falha em',s.type,e);return [];})}))),api('/api/custom-records/equipment-archive').catch(()=>[])]);const archivedByType=new Map(sources.map(src=>[src.type,new Set(archives.filter(a=>a.originalType===src.type).map(a=>String(a.originalId||a.parentId)))]));
    const alerts=[];
    for(const group of recordsByType)for(const record of group.records){if(archivedByType.get(group.source.type)?.has(String(record.id||record.Id)))continue;
      const due=String(record.validityDate||'').slice(0,10);if(!/^\d{4}-\d{2}-\d{2}$/.test(due))continue;
      const days=daysBetweenDateKeys(today,due);if(days>7)continue;
      alerts.push({type:group.source.type,view:group.source.view,label:group.source.label,id:record.id,tag:record.tag||'Sem TAG',due,days});
    }
    alerts.sort((a,b)=>a.days-b.days||String(a.tag).localeCompare(String(b.tag),'pt-BR'));
    if(count)count.textContent=String(alerts.length);
    if(count)count.classList.toggle('hidden',alerts.length===0);
    host.innerHTML=alerts.length?alerts.map(a=>`<div class="list-item validity-alert ${a.days<0?'expired':a.days===0?'due-today':'due-soon'}"><div><strong>${escapeAssetText(a.tag)} · ${escapeAssetText(a.label)}</strong><span>Validade: ${datePt(a.due)} · ${validityAlertStatus(a.days)}</span></div><button class="btn sm" onclick="jumpToAssetRecord('${a.type}','${a.id}')">Abrir cadastro</button></div>`).join(''):'<div class="list-item">Nenhum equipamento com validade próxima. Tudo em dia!</div>';
  }catch(e){host.innerHTML='<div class="list-item">Não foi possível consultar as validades. Atualize o painel para tentar novamente.</div>';console.error('Falha ao carregar alertas de validade:',e);}
}
async function loadDashboard(){
  try{
    const [orders, states, hiddenCompleted, dashApi] = await Promise.all([
      api('/api/production-orders'),
      api('/api/custom-records/archive-state'),
      api('/api/custom-records/completed-hidden'),
      api('/api/dashboard').catch(()=>({}))
    ]);

    const hiddenIds = new Set((hiddenCompleted||[]).map(r=>r.parentId||r.ParentId));
    const reopenedIds = new Set((states||[]).filter(st=>(st.status||st.Status)==='reopened').map(st=>st.parentId||st.ParentId));
    const isActive = o => o.status!=='Completed' || reopenedIds.has(o.id);
    const isConcluida = o => o.status==='Completed' && !hiddenIds.has(o.id) && !reopenedIds.has(o.id);
    const today = new Date(new Date().toDateString());

    let emAndamento=0, atrasadas=0, concluidas=0, naoIniciadas=0;
    const atrasadasList=[];
    const ativasList=[];

    for(const o of (orders||[])){
      if(isConcluida(o)){ concluidas++; continue; }
      if(!isActive(o)) continue;

      const start = o.dateStart ? new Date(o.dateStart+'T00:00:00') : null;
      const end = o.dateEnd ? new Date(o.dateEnd+'T00:00:00') : null;
      const startOk = start && !Number.isNaN(start.getTime());
      const endOk = end && !Number.isNaN(end.getTime());

      if(startOk && start > today){
        naoIniciadas++;
        ativasList.push({o, st:'Não iniciada', cl:'Draft', daysLate:0});
        continue;
      }
      if(endOk && end < today){
        atrasadas++;
        const daysLate = Math.max(1, Math.round((today - end)/86400000));
        atrasadasList.push({o, daysLate});
        ativasList.push({o, st:'Atrasada', cl:'OnHold', daysLate});
      } else {
        emAndamento++;
        ativasList.push({o, st:'Em andamento', cl:'InProgress', daysLate:0});
      }
    }

    // Ordena atrasadas pelas mais críticas
    atrasadasList.sort((a,b)=>b.daysLate - a.daysLate);

    const totalAll = emAndamento + atrasadas + concluidas + naoIniciadas;
    const pctConcluidas = totalAll ? Math.round(concluidas*100/totalAll) : 0;
    const pctNoPrazo = (emAndamento+atrasadas) ? Math.round(emAndamento*100/(emAndamento+atrasadas)) : 100;

    // KPI cards
    const cardsEl = document.getElementById('dashCards');
    if(cardsEl){
      cardsEl.innerHTML = `
        <div class="card cockpit-kpi success clickable" onclick="goOrdersFilter('Em andamento')">
          <div class="label">Em andamento</div>
          <div class="value">${emAndamento}</div>
          <div class="card-foot muted">Dentro do prazo</div>
        </div>
        <div class="card cockpit-kpi critical clickable" onclick="goOrdersFilter('Atrasada')">
          <div class="label">Atrasadas</div>
          <div class="value">${atrasadas}</div>
          <div class="card-foot muted">${atrasadas? 'Prioridade alta':'Tudo em dia'}</div>
        </div>
        <div class="card cockpit-kpi pending clickable" onclick="goOrdersFilter('Não iniciada')">
          <div class="label">Não iniciadas</div>
          <div class="value">${naoIniciadas}</div>
          <div class="card-foot muted">Aguardando início</div>
        </div>
        <div class="card cockpit-kpi completed clickable" onclick="goCompletedOrders()">
          <div class="label">Concluídas</div>
          <div class="value">${concluidas}</div>
          <div class="card-foot muted">${pctConcluidas}% do total</div>
        </div>
        <div class="card cockpit-kpi ontime">
          <div class="label">Taxa no prazo</div>
          <div class="value">${pctNoPrazo}%</div>
          <div class="progress-bar"><div class="progress-fill ${pctNoPrazo>=80?'ok':pctNoPrazo>=50?'warn':'bad'}" style="width:${pctNoPrazo}%"></div></div>
        </div>`;
    }

    // Obras PRT / PRL
    const projectHost = document.getElementById('dashProjectCards');
    if(projectHost){
      const activeOrders = (orders||[]).filter(o => (o.status!=='Completed'||reopenedIds.has(o.id)) && !hiddenIds.has(o.id));
      const prt = activeOrders.filter(o => o.projectWork==='PRT');
      const prl = activeOrders.filter(o => o.projectWork==='PRL');
      const prtLate = prt.filter(o => {
        const end = o.dateEnd ? new Date(o.dateEnd+'T00:00:00') : null;
        return end && !Number.isNaN(end.getTime()) && end < today && o.status!=='Completed';
      }).length;
      const prlLate = prl.filter(o => {
        const end = o.dateEnd ? new Date(o.dateEnd+'T00:00:00') : null;
        return end && !Number.isNaN(end.getTime()) && end < today && o.status!=='Completed';
      }).length;
      projectHost.innerHTML = `
        <div class="card clickable project-card prt" onclick="goOrdersFilter('','PRT')">
          <div class="label">Obra PRT · OPs abertas</div>
          <div class="value">${prt.length}</div>
          <div class="card-foot muted">${prtLate? prtLate+' atrasada(s)':'Sem atraso'}</div>
        </div>
        <div class="card clickable project-card prl" onclick="goOrdersFilter('','PRL')">
          <div class="label">Obra PRL · OPs abertas</div>
          <div class="value">${prl.length}</div>
          <div class="card-foot muted">${prlLate? prlLate+' atrasada(s)':'Sem atraso'}</div>
        </div>`;
    }

    const qualityHost = document.getElementById('dashQualityCards');
    if(qualityHost) qualityHost.innerHTML = '';

    // Barras de distribuição
    const progressHost = document.getElementById('dashProgressBars');
    if(progressHost){
      const rows = [
        {label:'Em andamento', n: emAndamento, color:'var(--success)'},
        {label:'Atrasadas', n: atrasadas, color:'var(--danger)'},
        {label:'Não iniciadas', n: naoIniciadas, color:'var(--not-started)'},
        {label:'Concluídas', n: concluidas, color:'var(--primary)'}
      ];
      const maxN = Math.max(1, ...rows.map(r=>r.n));
      progressHost.innerHTML = rows.map(r => `
        <div class="dist-row">
          <div class="dist-label">${r.label}</div>
          <div class="dist-track"><div class="dist-fill" style="width:${Math.round(r.n*100/maxN)}%;background:${r.color}"></div></div>
          <div class="dist-value">${r.n}</div>
        </div>`).join('');
    }

    // Lista de atrasadas
    const lateCount = document.getElementById('dashLateCount');
    if(lateCount){
      lateCount.textContent = String(atrasadas);
      lateCount.classList.toggle('hidden', !atrasadas);
    }
    const alertsEl = document.getElementById('dashAlerts');
    if(alertsEl){
      alertsEl.innerHTML = atrasadasList.length
        ? atrasadasList.slice(0,12).map(({o, daysLate}) => `
          <div class="list-item late-item clickable-row" onclick="showOrder && showOrder('${o.id}')">
            <div class="late-item-main">
              <strong>${o.orderNumber||'—'}</strong>
              <span class="late-days">${daysLate}d atraso</span>
            </div>
            <span>
              <span class="project-work-badge ${o.projectWork==='PRL'?'prl':'prt'}">${o.projectWork||'Obra —'}</span>
              ${o.productDescription||o.productCode||''} · Fim: ${datePt(o.dateEnd)}
            </span>
          </div>`).join('')
        : emptyState('Nenhuma OP atrasada','Bom trabalho — tudo dentro do prazo.');
    }

    // OPs ativas recentes
    const ordersEl = document.getElementById('dashOrders');
    if(ordersEl){
      const sorted = ativasList.slice(0,10);
      ordersEl.innerHTML = sorted.length
        ? sorted.map(({o, st, cl, daysLate}) => `
          <div class="list-item clickable-row" onclick="showOrder && showOrder('${o.id}')">
            <strong>${o.orderNumber||'—'}</strong>
            <span>
              <span class="project-work-badge ${o.projectWork==='PRL'?'prl':'prt'}">${o.projectWork||'Obra —'}</span>
              ${o.productCode||''} · ${badge(cl)} ${st}${daysLate?` · <span class="late-text">${daysLate}d</span>`:''}
            </span>
          </div>`).join('')
        : emptyState('Nenhuma OP ativa','Crie uma nova ordem de produção para começar.');
    }

    await loadValidityAlerts();
    await loadExternalEquipmentDashboard();
    try{ await enrichDashboardManagement(orders, typeof atrasadas==='number'?atrasadas:(document.getElementById('dashLateCount')?parseInt(document.getElementById('dashLateCount').textContent||'0',10):0)); }catch(_e){}


    try{
      const n = document.querySelectorAll('#dashValidityAlerts .validity-alert, #dashValidityAlerts .list-item').length;
      const empty = document.querySelector('#dashValidityAlerts .list-item')?.textContent || '';
      updateValidityBanner((empty.includes('Tudo em dia')||empty.includes('Nenhum')) ? 0 : n);
    }catch(_){}
  }catch(e){
    toast('Erro ao carregar dashboard: '+e.message, false);
  }
}

async function jumpToAssetRecord(type,recordId){
  const view=type==='calibration-equipment'?'calibration':type==='machine-maintenance'?'maintenance':'equipment-calibration';
  const nav=document.querySelector(`.nav-btn[data-view="${view}"]`);if(nav)nav.click();
  setTimeout(()=>{const details=document.getElementById(`asset-record-${recordId}`)||document.getElementById(`weld-record-${recordId}`);if(details){details.open=true;details.scrollIntoView({behavior:'smooth',block:'center'});}},350);
}
async function loadOrders(){try{const orders=await api('/api/production-orders'),states=await api('/api/custom-records/archive-state');document.getElementById('ordersTable').innerHTML=orders.filter(o=>o.status!=='Completed'||states.some(st=>st.parentId===o.id&&st.status==='reopened')).map(o=>{const today=new Date(new Date().toDateString());const start=o.dateStart?new Date(o.dateStart+'T00:00:00'):null;const end=o.dateEnd?new Date(o.dateEnd+'T00:00:00'):null;let obraStatus,cl;if(o.status==='Completed'){obraStatus='Concluída';cl='Completed';}else if(start&&!Number.isNaN(start.getTime())&&start>today){obraStatus='Não iniciada';cl='NotStarted';}else if(end&&!Number.isNaN(end.getTime())&&end<today){obraStatus='Atrasada';cl='OnHold';}else{obraStatus='Em andamento';cl='InProgress';}const work=escapeAssetText(o.projectWork||'—');return `<tr class="status-${cl}" style="cursor:pointer" onclick="showOrder('${o.id}')"><td><strong>${o.orderNumber}</strong></td><td><span class="project-work-badge ${work==='PRL'?'prl':'prt'}">${work}</span></td><td>${o.customerName||'—'}</td><td class="hide-mobile">${o.purchaseOrder||'—'}</td><td class="hide-mobile">${o.productDescription||o.productCode}</td><td class="hide-mobile">${datePt(o.dateStart)}</td><td>${datePt(o.dateEnd)}</td><td>${badge(cl)} ${obraStatus}</td><td class="hide-mobile"><button class="btn sm" onclick="event.stopPropagation();showOrder('${o.id}')">Detalhes</button>${obraStatus==='Não iniciada'?`<button class="btn sm primary" onclick="event.stopPropagation();startProductionOrder('${o.id}')">Iniciar OP</button>`:''}${!isReadonly()?`<button class="btn sm danger" onclick="event.stopPropagation();deleteProductionOrder('${o.id}')">Excluir OP</button>`:''}</td><td class="show-mobile-only"><div class="actions-menu"><button class="btn sm" onclick="toggleActionsMenu(this,event)">⋯</button><div class="actions-panel"><button class="btn sm" onclick="showOrder('${o.id}')">Detalhes</button>${obraStatus==='Não iniciada'&&!isReadonly()?`<button class="btn sm primary" onclick="event.stopPropagation();startProductionOrder('${o.id}')">Iniciar OP</button>`:''}${!isReadonly()?`<button class="btn sm danger" onclick="event.stopPropagation();deleteProductionOrder('${o.id}')">Excluir OP</button>`:''}</div></div></td></tr>`;}).join('')||'<tr><td colspan="10" style="text-align:center;color:var(--muted);padding:24px">Nenhuma ordem de produção. Clique em + Nova OP para cadastrar.</td></tr>';filterOrdersTable(); }catch(e){toast('Erro ao listar OPs: '+e.message,false);}}
async function showOrder(id){try{const o=await api(`/api/production-orders/${id}`);const el=document.getElementById('orderDetail');if(!el)throw new Error('Área de detalhes não encontrada');el.classList.remove('hidden');el.style.display='block';const meta=o.customMetadata||{};const processes=await api('/api/custom-records/order-process?parentId='+encodeURIComponent(id));const laborEntries=await api('/api/custom-records/order-labor?parentId='+encodeURIComponent(id)).catch(()=>[]);const auditRecords=await api('/api/custom-records/audit-log?parentId='+encodeURIComponent(id)).catch(()=>[]);const orderStates=await api('/api/custom-records/archive-state');const isClosed=orderStates.some(st=>st.parentId===id&&st.status==='closed');const notStarted=isNotStarted({dateStart:(meta&&(meta.dateStart||meta.DateStart))||o.dateStart||o.plannedStartDate});const isProcessReadOnly=isClosed||o.status==='Completed'||notStarted;const processHtml=processes.map(p=>{const done=p.status==='Concluído',approved=p.approval==='Aprovado',started=!!p.startedAt;return `<div class="list-item"><strong>${p.processName||'Processo sem nome'}</strong><span>${p.description||''} · ${p.status||'Pendente'} · ${p.approval||'Não aprovado'}<br>Início: ${formatDateTime(p.startedAt||p.createdAt)} · Fim: ${formatDateTime(p.endedAt)}</span>${!isProcessReadOnly&&!started?`<button class="btn sm" onclick="updateOrderProcess('${p.id}','${id}','started')">Iniciar</button>`:''}${!isProcessReadOnly&&!done?`<button class="btn sm" onclick="updateOrderProcess('${p.id}','${id}','completed')">Concluir</button>`:''}${!isProcessReadOnly&&!approved?`<button class="btn sm success" onclick="updateOrderProcess('${p.id}','${id}','approved')">Aprovar</button>`:''}${!isProcessReadOnly?`<button class="btn sm danger" onclick="deleteOrderProcess('${p.id}','${id}')">Excluir</button>`:''}</div>`}).join('');const laborList=Array.isArray(laborEntries)?laborEntries:[];
const laborTotal=laborList.reduce((s,r)=>s+(parseFloat(r.hours||r.Hours||0)||0),0);
const laborCostTotal=laborList.reduce((s,r)=>{const h=parseFloat(r.hours||r.Hours||0)||0;const rate=parseFloat(r.hourlyRate??r.rate??0)||0;const c=parseFloat(r.totalCost??r.total??(h*rate))||0;return s+c;},0);
const laborHtml=laborList.map(r=>{
  const who=String(r.workerName||r.WorkerName||r.name||'-');
  const role=String(r.role||r.Role||r.function||r.Function||'-');
  const hrs=parseFloat(r.hours||r.Hours||0)||0;
  const day=r.workDate||r.WorkDate||r.date||'';
  const notes=String(r.notes||r.Notes||'');
  const rate=parseFloat(r.hourlyRate??r.rate??0)||0;
  const cost=parseFloat(r.totalCost??r.total??(hrs*rate))||0;
  const rid=String(r.id||r.Id||'');
  const costTxt=cost?(' · '+((typeof formatBRL==='function')?formatBRL(cost):('R$ '+cost.toFixed(2)))):'';
  const rateTxt=rate?(' · R$ '+rate.toFixed(2)+'/h'):'';
  const dayTxt=day?(' · '+datePt(day)):'';
  const notesTxt=notes?(' · '+notes):'';
  const delBtn=!isProcessReadOnly?('<button class="btn sm danger" onclick="deleteOrderLabor(\''+rid+'\',\''+id+'\')">Excluir</button>'):'';
  return '<div class="list-item"><strong>'+who+'</strong><span>'+role+' · '+hrs+' h'+rateTxt+costTxt+dayTxt+notesTxt+'</span>'+delBtn+'</div>';
}).join('');
const auditHtml=(auditRecords||[]).slice().sort((a,b)=>String(b.at||b.timestamp||'').localeCompare(String(a.at||a.timestamp||''))).map(a=>`<div class=\"list-item\"><strong>${escapeAssetText(a.action||a.Action||'Alteração')}</strong><span>${escapeAssetText(a.user||a.User||'Usuário')} · ${escapeAssetText(a.role||a.Role||'')} · ${formatDateTime(a.at||a.timestamp)}</span><small>${escapeAssetText(a.detail||a.Detail||a.method||'')}</small></div>`).join('');const dateStart=meta.dateStart||o.actualStartDate||o.plannedStartDate,dateEnd=meta.dateEnd||o.actualEndDate||o.plannedEndDate;el.innerHTML=`<div style="display:flex;justify-content:space-between;align-items:start;margin-bottom:12px"><div><h3 style="color:var(--text);margin:0">${o.orderNumber||'OP'} — ${o.productDescription||o.productCode||''}</h3><div style="color:var(--muted);margin-top:6px;font-size:13px">Cliente: ${o.customerName||'—'} · Status: ${badge(o.status)} · Obra: <span class="project-work-badge ${meta.projectWork==='PRL'?'prl':'prt'}">${escapeAssetText(meta.projectWork||'—')}</span><br>OC: ${meta.purchaseOrder||'—'} · Responsável: ${meta.responsible||'—'} · Início: ${datePt(dateStart)} · Fim: ${datePt(dateEnd)}${!meta.projectWork&&!isReadonly()?`<br><button class="btn sm" onclick="setOrderProjectWork('${o.id}')">Definir obra PRT/PRL</button>`:''}${o.holdReason&&o.holdReason!=='None'?` · Hold: <strong>${o.holdReason}</strong> — ${o.holdNotes||''}`:''}</div></div><div>${(!isClosed&&o.status!=='Completed'&&processes.length>0&&processes.every(p=>p.status==='Concluído'&&p.approval==='Aprovado'))?`<button class="btn sm primary" onclick="completeOrder('${o.id}')">Concluir OP e mover para concluídas</button>`:''}<button class="btn sm" onclick="closeOrderDetail()">Fechar</button></div></div><section class="panel"><h3>Processos realizados</h3>${!isProcessReadOnly?`<button class="btn sm primary" onclick="addOrderProcess('${o.id}')">+ Adicionar processo</button>`:notStarted?`<span class="badge Draft">OP NÃO INICIADA · INICIE A OP PARA ADICIONAR PROCESSOS</span>`:`<span class="badge Completed">PROCESSOS BLOQUEADOS · SOMENTE LEITURA</span>`}<div class="list">${processHtml||'<small class="muted">Nenhum processo cadastrado nesta OP.</small>'}</div></section><section class="panel"><h3>Mão de obra · quem trabalhou</h3>${!isProcessReadOnly?`<button class="btn sm primary" onclick="addOrderLabor('${o.id}')">+ Registrar horas</button>`:''}<div class="muted" style="margin:8px 0">Total apontado: <strong>${laborTotal} h</strong> · <strong>${(typeof formatBRL==='function'?formatBRL(laborCostTotal):('R$ '+Number(laborCostTotal||0).toFixed(2)))}</strong> · ${laborList.length} registro(s)</div><div class="list">${laborHtml||'<small class="muted">Nenhum apontamento de horas nesta OP.</small>'}</div></section><section class="panel"><h3>Materiais e rastreabilidade</h3>${clientRoleCanWrite('/api/custom-records/order-material','POST')&&!isProcessReadOnly?`<button class="btn sm primary" onclick="addMaterialToOrder('${o.id}')">+ Adicionar material</button>`:''}<div id="materials-${o.id}" class="list"></div></section><section class="panel"><h3>Checklist de Data Book</h3><div id="db-checklist-${o.id}" class="db-checklist-host"><small class="muted">Carregando checklist…</small></div></section><section class="panel"><h3>Histórico de alterações · Auditoria</h3><div class="list">${auditHtml||'<small class="muted">Nenhuma alteração registrada para esta OP.</small>'}</div></section>`;await renderOrderMaterials(id);try{if(typeof renderDataBookChecklist==='function')renderDataBookChecklist(o.id,'db-checklist-'+o.id);}catch(_){}el.scrollIntoView({behavior:'smooth'});}catch(e){toast('Erro ao carregar OP: '+e.message,false);}}
async function addOrderProcess(orderId){document.getElementById('modalContent').innerHTML=`<h2>Adicionar processo</h2><div class="form-group"><label>Nome do processo</label><input id="proc-name" placeholder="Ex.: corte, montagem, soldagem" /></div><div class="form-group"><label>Descrição / observações</label><input id="proc-desc" /></div><div class="form-actions"><button class="btn" onclick="closeModal()">Cancelar</button><button class="btn primary" onclick="submitOrderProcess('${orderId}')">Salvar</button></div>`;document.getElementById('modal').classList.remove('hidden');}
async function submitOrderProcess(orderId){const processName=document.getElementById('proc-name')?.value?.trim();if(!processName){toast('Informe o nome do processo',false);return;}const description=document.getElementById('proc-desc')?.value||'';try{setLoading(true);await api('/api/custom-records/order-process',{method:'POST',body:JSON.stringify({id:crypto.randomUUID(),parentId:orderId,processName,description,status:'Pendente',approval:'Não aprovado',createdAt:new Date().toISOString()})});closeModal();toast('Processo adicionado');showOrder(orderId);logAudit('processo_adicionado',orderId,processName);}catch(e){toast(e.message,false);}finally{setLoading(false);}}
async function updateOrderProcess(recordId,orderId,action){try{const records=await api('/api/custom-records/order-process?parentId='+encodeURIComponent(orderId));const p=records.find(x=>x.id===recordId);if(!p)return;const now=new Date().toISOString();const update={...p,status:action==='completed'?'Concluído':p.status,approval:action==='approved'?'Aprovado':p.approval,startedAt:action==='started'?(p.startedAt||now):p.startedAt,endedAt:action==='completed'?now:p.endedAt,updatedAt:now};await api('/api/custom-records/order-process',{method:'POST',body:JSON.stringify(update)});toast(action==='started'?'Processo iniciado':action==='completed'?'Processo concluído':'Processo aprovado');showOrder(orderId);}catch(e){toast(e.message,false);}}
async function deleteOrderProcess(recordId,orderId){if(!(await modalConfirm('Excluir este processo?')))return;try{await api(`/api/custom-records/order-process/${recordId}`,{method:'DELETE'});toast('Processo excluído');showOrder(orderId);}catch(e){toast(e.message,false);}}
async function deleteProductionOrder(id){if(isReadonly()){toast('Modo leitura: exclusão bloqueada',false);return;}if(!(await modalConfirm('Excluir esta OP permanentemente? Os registros e anexos associados também serão excluídos.','Excluir OP')))return;try{setLoading(true);await api(`/api/production-orders/${id}`,{method:'DELETE'});toast('OP excluída');logAudit('op_excluida',id,'Exclusão permanente');document.getElementById('orderDetail')?.classList.add('hidden');loadOrders();loadDashboard();loadCompletedOrders();loadOrders();refreshCurrentView();}catch(e){toast(e.message,false);}finally{setLoading(false);}}
async function releaseOrder(id){try{await api(`/api/production-orders/${id}/release`,{method:'POST'});toast('OP liberada');loadOrders();loadDashboard();}catch(e){toast(e.message,false);}}
async function startOp(orderId,opId){try{await api(`/api/production-orders/${orderId}/operations/${opId}/start`,{method:'POST',body:JSON.stringify({operatorId:'OPER-UI',productionOrderId:orderId,operationId:opId})});toast('Operação iniciada');showOrder(orderId);}catch(e){toast(e.message,false);}}
async function completeOp(orderId,opId){try{await api(`/api/production-orders/${orderId}/operations/${opId}/complete`,{method:'POST',body:JSON.stringify({actualHours:4,productionOrderId:orderId,operationId:opId})});toast('Operação concluída');showOrder(orderId);}catch(e){toast(e.message,false);}}
async function doInspection(orderId,opId,passed){let failureDescription=null;if(!passed){failureDescription=await modalPrompt('Descreva a não conformidade:','Defeito detectado na inspeção');if(failureDescription===null)return;}try{await api('/api/inspections',{method:'POST',body:JSON.stringify({productionOrderId:orderId,operationId:opId,inspectionType:'Visual + LP',passed,inspectorId:'INSP-UI',failureDescription})});toast(passed?'Inspeção aprovada':'Inspeção reprovada — OP colocada em Hold');showOrder(orderId);loadOrders();loadDashboard();}catch(e){toast(e.message,false);}}
async function completeOrder(id){try{await api(`/api/production-orders/${id}/complete`,{method:'POST'});await api('/api/custom-records/archive-state',{method:'POST',body:JSON.stringify({id,parentId:id,status:'completed',updatedAt:new Date().toISOString()})});toast('OP finalizada');document.getElementById('orderDetail')?.classList.add('hidden');loadOrders();loadDashboard();loadCompletedOrders();}catch(e){toast(e.message,false);}}
async function genDataBook(id){try{const r=await api(`/api/production-orders/${id}/databook`,{method:'POST'});toast('Data Book gerado: '+r.id);loadDataBooks();}catch(e){toast(e.message,false);}}
function openCreateOrder(){if(!assertCanWrite())return;document.getElementById('modal').classList.remove('hidden');document.getElementById('modalContent').innerHTML=`<h2>Nova Ordem de Produção</h2><div class="form-group"><label>Número da OP</label><input id="f-number" value="OP-2026-${String(Date.now()).slice(-4)}"/></div><div class="form-group"><label>Código do Produto</label><input id="f-code" value="TQ-50000L-A516"/></div><div class="form-group"><label>Descrição</label><input id="f-desc" value="Tanque 50.000L ASTM A516 Gr.70"/></div><div class="form-group"><label>Cliente</label><input id="f-cust" value="Cliente Industrial"/></div><div class="form-group"><label>Ordem de compra</label><input id="f-po" placeholder="Número da OC/compra"/></div><div class="form-group"><label>Responsável pela obra</label><input id="f-responsible" placeholder="Nome do responsável"/></div><div class="form-group"><label>Obra <span class="required">*</span></label><select id="f-projectWork" required><option value="">Selecione a obra</option><option value="PRT">PRT</option><option value="PRL">PRL</option></select></div><div class="form-group"><label>Data de início</label><input id="f-start" type="date" required/></div><div class="form-group"><label>Data de fim prevista</label><input id="f-end" type="date" required/></div><div class="form-group"><label>Quantidade</label><input id="f-qty" type="number" value="1"/></div><div class="form-actions"><button class="btn" onclick="closeModal()">Cancelar</button><button class="btn primary" onclick="createOrder()">Criar OP</button></div>`;}
async function createOrder(){try{const start=document.getElementById('f-start').value,end=document.getElementById('f-end').value,projectWork=document.getElementById('f-projectWork')?.value||'';if(!projectWork){toast('Selecione a obra PRT ou PRL.',false);return;}if(!start||!end){toast('Informe as datas de início e fim',false);return;}if(end<start){toast('A data de fim deve ser igual ou posterior à data de início',false);return;}const body={orderNumber:document.getElementById('f-number').value,productId:crypto.randomUUID(),productCode:document.getElementById('f-code').value,productDescription:document.getElementById('f-desc').value,quantity:Number(document.getElementById('f-qty').value)||1,customerName:document.getElementById('f-cust').value};const created=await api('/api/production-orders',{method:'POST',body:JSON.stringify(body)});const id=created.id||created.Id;await api('/api/custom-records/order-meta',{method:'POST',body:JSON.stringify({id:crypto.randomUUID(),parentId:id,dateStart:start,dateEnd:end,purchaseOrder:document.getElementById('f-po').value,responsible:document.getElementById('f-responsible').value,projectWork})});closeModal();toast('OP criada com sucesso');loadOrders();loadDashboard();}catch(e){toast(e.message,false);}}
function closeModal(){document.getElementById('modal').classList.add('hidden');}
// Attachments and reusable custom records
async function uploadFile(parentType,parentId,category,file){if(!assertCanWrite())throw new Error("Somente leitura");const fd=new FormData();fd.append('file',file);const session=getSession()||{};const r=await fetch(`${API}/api/attachments/${parentType}/${parentId}/${category}`,{method:'POST',headers:session.token?{'X-TankFlow-Session':session.token}:{},body:fd});if(!r.ok)throw new Error(await r.text());return r.json();}
async function renderAttachments(parentType,parentId,category,targetId){const el=document.getElementById(targetId);if(!el)return;const files=await api(`/api/attachments/${parentType}/${parentId}${category==null?'':'?category='+encodeURIComponent(category)}`);el.innerHTML=files.map(f=>`<span class="file-entry"><a class="file-link" href="${f.url}" target="_blank" rel="noopener" onclick="event.preventDefault();previewAttachment('${f.url}','${(f.fileName||'').replace(/\\/g,'\\\\').replace(/'/g,'\\\'')}','${f.contentType||''}')">${f.fileName}</a><button class="btn sm danger" onclick="deleteAttachment('${f.id}')">Excluir</button></span>`).join('')||'<small class="muted">Nenhum arquivo anexado</small>'; }
async function renderWelderAttachments(id,targetId){const el=document.getElementById(targetId);if(!el)return;const files=await api(`/api/attachments/welder/${id}`);el.innerHTML=files.map(f=>`<span class="file-entry"><a class="file-link" href="${f.url}" target="_blank" rel="noopener" onclick="event.preventDefault();previewAttachment('${f.url}','${(f.fileName||'').replace(/'/g,'\\\'')}','${f.contentType||''}')">${f.category}: ${f.fileName}</a><button class="btn sm danger" onclick="deleteAttachment('${f.id}')">Excluir</button></span>`).join('')||'<small class="muted">Nenhum documento anexado</small>';}
async function sectionHidden(orderId,section){const records=await api('/api/custom-records/section-hidden?parentId='+encodeURIComponent(orderId));return records.some(r=>r.section===section);}
async function hideOrderSection(orderId,section,ask=true){if(ask&&!(await modalConfirm('Remover esta OP somente desta seção? A OP geral não será excluída.')))return;try{await api('/api/custom-records/section-hidden',{method:'POST',body:JSON.stringify({id:crypto.randomUUID(),parentId:orderId,section,hiddenAt:new Date().toISOString()})});toast('OP removida desta seção');refreshCurrentView();}catch(e){toast(e.message,false);}}
async function restoreOrderSection(recordId){try{await api(`/api/custom-records/section-hidden/${recordId}`,{method:'DELETE'});toast('OP restaurada na seção');refreshCurrentView();}catch(e){toast(e.message,false);}}
async function deleteRemovedSection(recordId){if(!(await modalConfirm('Excluir permanentemente este registro da lista de removidas? A OP continuará oculta nesta seção.')))return;try{const hidden=await api('/api/custom-records/section-hidden');const r=hidden.find(x=>x.id===recordId);if(!r)throw new Error('Registro de remoção não encontrado');await api('/api/custom-records/section-hidden-permanent',{method:'POST',body:JSON.stringify({id:crypto.randomUUID(),parentId:r.parentId,section:r.section,deletedAt:new Date().toISOString()})});await api(`/api/custom-records/section-hidden/${recordId}`,{method:'DELETE'});toast('Registro excluído permanentemente da lista');refreshCurrentView();}catch(e){toast(e.message,false);}}
async function loadWelding(){try{const welders=await api('/api/welding/welders');document.getElementById('weldersList').innerHTML=welders.map(w=>{const expiryRaw=w.expiryDate||w.ExpiryDate;const expiryParts=String(expiryRaw||'').slice(0,10).split('-').map(Number);const expiry=expiryParts.length===3&&expiryParts.every(Number.isFinite)?new Date(expiryParts[0],expiryParts[1]-1,expiryParts[2]):null;const days=expiry&&!Number.isNaN(expiry.getTime())?Math.round((expiry-new Date(new Date().getFullYear(),new Date().getMonth(),new Date().getDate()))/86400000):null;const status=days===null?'Validade não informada':days<0?'VENCIDO':days<=30?'VENCE EM '+days+' DIA(S)':days<=60?'ATENÇÃO · '+days+' DIA(S)':'VÁLIDO';const color=days===null||days<0?'var(--danger)':days<=30?'var(--danger)':days<=60?'var(--warning)':'var(--success)';return `<div class="list-item"><strong>${w.welderName} (${w.welderId})</strong><span>${w.process} · ${w.position} · Validade: ${expiry&&!Number.isNaN(expiry.getTime())?expiry.toLocaleDateString('pt-BR'):'—'}</span><span style="display:inline-flex;margin-top:5px;padding:4px 8px;border-radius:10px;font-weight:700;font-size:11px;color:${color};border:1px solid ${color}">${status}</span><div id="welderfiles-${w.id}"></div><button class="btn sm" onclick="uploadWelderDoc('${w.id}','RQPS')">Anexar RQPS</button><button class="btn sm" onclick="uploadWelderDoc('${w.id}','EPS')">Anexar EPS</button><button class="btn sm" onclick="uploadWelderDoc('${w.id}','CQS')">Anexar CQS</button><button class="btn sm danger" onclick="deleteWelder('${w.id}')">Remover soldador</button></div>`}).join('')||'<div class="list-item">Nenhum soldador</div>';for(const w of welders)await renderWelderAttachments(w.id,`welderfiles-${w.id}`);await loadWeldersByOrder(welders);}catch(e){toast(e.message,false);}}
async function loadWeldersByOrder(welders){const orders=await api('/api/production-orders'),hidden=await api('/api/custom-records/section-hidden'),states=await api('/api/custom-records/archive-state'),removed=hidden.filter(r=>r.section==='welding'),permanent=await api('/api/custom-records/section-hidden-permanent'),visible=[];for(const o of orders){if(removed.some(r=>r.parentId===o.id)||permanent.some(r=>r.parentId===o.id&&r.section==='welding')||states.some(st=>st.parentId===o.id&&st.status==='closed')||isNotStarted(o))continue;const linked=await api('/api/custom-records/order-welder?parentId='+encodeURIComponent(o.id));visible.push({order:o,linked});}const host=document.getElementById('weldingOrdersList');if(!host)return;const expandedTitles=captureExpandedOrderCards(host);host.innerHTML=visible.map(({order:o,linked})=>`<details class="tf-acc"><summary><strong>${o.orderNumber} · <span class="project-work-badge ${o.projectWork==='PRL'?'prl':'prt'}">${o.projectWork||'Obra —'}</span> · ${o.productDescription||o.productCode}</strong> <span class="muted">${o.customerName||'Cliente não informado'}</span></summary><div class="tf-acc-body"><button class="btn sm" onclick="assignWelderToOrder('${o.id}')">+ Vincular soldador</button><button class="btn sm success" onclick="archiveOrderCategory('${o.id}','welding')">Arquivar soldagem desta OP</button><button class="btn sm danger" onclick="hideOrderSection('${o.id}','welding',false)">Concluído · remover OP</button><div id="opwelders-${o.id}" class="sublist"></div></div></details>`).join('')||'<div class="list-item">Nenhuma OP</div>';restoreExpandedOrderCards(host,expandedTitles);for(const {order:o} of visible)await renderOrderWelders(o.id,welders);if(removed.length)host.innerHTML+=`<details class="list-item"><summary>OPs removidas desta seção (${removed.length})</summary>${removed.map(r=>`<div class="list-item">OP ${(orders.find(o=>o.id===r.parentId)?.orderNumber||r.parentId)}<button class="btn sm" onclick="restoreOrderSection('${r.id}')">Restaurar</button><button class="btn sm danger" onclick="deleteRemovedSection('${r.id}')">Excluir</button></div>`).join('')}</details>`;}
async function renderOrderWelders(orderId,welders){const records=await api('/api/custom-records/order-welder?parentId='+encodeURIComponent(orderId)),target=document.getElementById(`opwelders-${orderId}`);if(!target)return;target.innerHTML=records.map(r=>{const w=welders.find(x=>x.id===r.welderId);return `<div class="list-item"><strong>${r.welderName||w?.welderName||'Soldador removido'} · ${r.welderId||''}</strong><span>${r.process||w?.process||''} · ${r.position||w?.position||''}</span><div id="opwfiles-${r.id}"></div><button class="btn sm" onclick="uploadOrderWelderDoc('${r.id}','EPS')">EPS</button><button class="btn sm" onclick="uploadOrderWelderDoc('${r.id}','RQPS')">RQPS</button><button class="btn sm" onclick="uploadOrderWelderDoc('${r.id}','CQS')">CQS</button></div>`;}).join('')||'<small class="muted">Nenhum soldador vinculado a esta OP</small>';for(const r of records)await renderAttachments('order-welder',r.id,null,`opwfiles-${r.id}`);}
async function assignWelderToOrder(orderId){const welders=await api('/api/welding/welders');if(!welders.length){toast('Cadastre um soldador primeiro',false);return;}const opts=welders.map(w=>`<option value="${w.id}">${w.welderName} (${w.welderId})</option>`).join('');document.getElementById('modalContent').innerHTML=`<h2>Vincular soldador</h2><div class="form-group"><label>Soldador</label><select id="aw-welder">${opts}</select></div><div class="form-actions"><button class="btn" onclick="closeModal()">Cancelar</button><button class="btn primary" onclick="submitAssignWelder('${orderId}')">Vincular</button></div>`;document.getElementById('modal').classList.remove('hidden');}
async function submitAssignWelder(orderId){const welders=await api('/api/welding/welders');const id=document.getElementById('aw-welder')?.value;const w=welders.find(x=>x.id===id);if(!w){toast('Seleção inválida',false);return;}try{setLoading(true);await api('/api/custom-records/order-welder',{method:'POST',body:JSON.stringify({id:crypto.randomUUID(),parentId:orderId,welderId:w.id,welderCode:w.welderId,welderName:w.welderName})});closeModal();toast('Soldador vinculado');loadWelding();logAudit('soldador_vinculado',orderId,w.welderName);}catch(e){toast(e.message,false);}finally{setLoading(false);}}
function uploadOrderWelderDoc(recordId,category){const input=document.createElement('input');input.type='file';input.accept='.pdf,.jpg,.jpeg,.png';input.onchange=async()=>{if(!input.files[0])return;try{await uploadFile('order-welder',recordId,category,input.files[0]);toast(`${category} anexado à OP`);loadWelding();}catch(e){toast(e.message,false);}};input.click();}
async function deleteWelder(id){if(!(await modalConfirm('Remover este soldador do cadastro geral? Documentos e registros antigos vinculados às OPs serão preservados.')))return;try{await api(`/api/welding/welders/${id}`,{method:'DELETE'});toast('Soldador removido do cadastro');loadWelding();}catch(e){toast(e.message,false);}}
function openWelderForm(){document.getElementById('modal').classList.remove('hidden');document.getElementById('modalContent').innerHTML=`<h2>Cadastrar Soldador</h2><div class="form-group"><label>Código/identificação</label><input id="welder-id" required></div><div class="form-group"><label>Nome</label><input id="welder-name" required></div><div class="form-group"><label>Processo</label><input id="welder-process" placeholder="SMAW, GTAW, GMAW..." required></div><div class="form-group"><label>Posição</label><input id="welder-position"></div><div class="form-group"><label>Grupo material</label><input id="welder-material"></div><div class="form-group"><label>Faixa espessura</label><input id="welder-thickness"></div><div class="form-group"><label>Data qualificação</label><input id="welder-qual" type="date"></div><div class="form-group"><label>Validade</label><input id="welder-exp" type="date"></div><div class="form-group"><label>Nº certificado</label><input id="welder-cert"></div><div class="form-actions"><button class="btn" onclick="closeModal()">Cancelar</button><button class="btn primary" onclick="createWelder()">Salvar</button></div>`;}
async function createWelder(){try{if(!document.getElementById('welder-qual').value||!document.getElementById('welder-exp').value){toast('Informe as datas de qualificação e validade',false);return;}const body={welderId:document.getElementById('welder-id').value,welderName:document.getElementById('welder-name').value,process:document.getElementById('welder-process').value,position:document.getElementById('welder-position').value,materialGroup:document.getElementById('welder-material').value,thicknessRange:document.getElementById('welder-thickness').value,qualificationDate:document.getElementById('welder-qual').value,expiryDate:document.getElementById('welder-exp').value,certificateNumber:document.getElementById('welder-cert').value};const result=await api('/api/welding/welders',{method:'POST',body:JSON.stringify(body)});closeModal();toast('Soldador cadastrado');loadWelding();}catch(e){toast(e.message,false);}}
function uploadWelderDoc(id,category){const input=document.createElement('input');input.type='file';input.accept='.pdf,.jpg,.jpeg,.png';input.onchange=async()=>{if(!input.files[0])return;try{await uploadFile('welder',id,category,input.files[0]);toast(`${category} anexado`);loadWelding();}catch(e){toast(e.message,false);}};input.click();}
async function loadMaterials(){try{const orders=await api('/api/production-orders'),hidden=await api('/api/custom-records/section-hidden'),states=await api('/api/custom-records/archive-state'),removed=hidden.filter(r=>r.section==='materials'),permanent=await api('/api/custom-records/section-hidden-permanent');const visible=[];for(const o of orders){if(removed.some(r=>r.parentId===o.id)||permanent.some(r=>r.parentId===o.id&&r.section==='materials')||states.some(st=>st.parentId===o.id&&st.status==='closed')||isNotStarted(o))continue;const materials=await api('/api/custom-records/order-material?parentId='+encodeURIComponent(o.id));visible.push({o,materials});}const materialsHost=document.getElementById('materialsList');const expandedTitles=captureExpandedOrderCards(materialsHost);materialsHost.innerHTML=visible.map(({o,materials})=>`<details class="tf-acc material-op"><summary><strong>${o.orderNumber} · <span class="project-work-badge ${o.projectWork==='PRL'?'prl':'prt'}">${o.projectWork||'Obra —'}</span> · ${o.productDescription||o.productCode}</strong></summary><div class="tf-acc-body"><button class="btn sm primary" onclick="addMaterialToOrder('${o.id}')">+ Material</button><button class="btn sm success" onclick="archiveOrderCategory('${o.id}','materials')">Arquivar OP concluída</button><button class="btn sm danger" onclick="hideOrderSection('${o.id}','materials',false)">Concluído · remover OP</button><div id="materials-${o.id}" class="sublist"></div><section class="panel"><h4>Certificado de consumíveis de solda — Data Book</h4><button class="btn sm" onclick="uploadDataBookDoc('${o.id}','consumiveis-solda')">Anexar certificado de consumíveis</button><div id="consumiveis-${o.id}" class="list"></div></section></div></details>`).join('')||emptyState('Nenhuma OP em materiais','OPs não iniciadas ficam ocultas até serem iniciadas.');for(const {o} of visible){await renderOrderMaterials(o.id);await renderDataBookDocAttachments(o.id,'consumiveis-solda',`consumiveis-${o.id}`);}if(removed.length)document.getElementById('materialsList').innerHTML+=`<details class="list-item"><summary>OPs removidas desta seção (${removed.length})</summary>${removed.map(r=>`<div class="list-item">OP ${(orders.find(o=>o.id===r.parentId)?.orderNumber||r.parentId)}<button class="btn sm" onclick="restoreOrderSection('${r.id}')">Restaurar</button><button class="btn sm danger" onclick="deleteRemovedSection('${r.id}')">Excluir</button></div>`).join('')}</details>`;}catch(e){toast(e.message,false);}}
let _heatCertificateLookupCache=null,_heatCertificateLookupAt=0;
async function getHeatCertificateLookup(){if(_heatCertificateLookupCache&&Date.now()-_heatCertificateLookupAt<30000)return _heatCertificateLookupCache;const all=await api('/api/custom-records/order-material').catch(()=>[]);const heatKey=m=>String(m.heatNumber||m.HeatNumber||m.heat||'').trim().toUpperCase();const byHeat=new Map();for(const m of all||[]){const h=heatKey(m);if(!h)continue;if(!byHeat.has(h))byHeat.set(h,[]);byHeat.get(h).push(m);}const fileCache=new Map();const getFiles=async m=>{const mid=m.id||m.Id;if(!mid)return[];if(fileCache.has(mid))return fileCache.get(mid);const f=await api(`/api/attachments/material/${encodeURIComponent(mid)}?category=certificado`).catch(()=>[]);fileCache.set(mid,f||[]);return f||[];};_heatCertificateLookupCache={byHeat,heatKey,getFiles};_heatCertificateLookupAt=Date.now();return _heatCertificateLookupCache;}
async function renderOrderMaterials(id){const materials=await api('/api/custom-records/order-material?parentId='+encodeURIComponent(id)),target=document.getElementById('materials-'+id);if(!target)return;const lookup=await getHeatCertificateLookup();const resolved=await Promise.all(materials.map(async m=>{const own=await lookup.getFiles(m);if(own.length)return {m,files:own,shared:false};const h=lookup.heatKey(m);const peers=(lookup.byHeat.get(h)||[]).filter(x=>String(x.id||x.Id)!==String(m.id||m.Id));for(const peer of peers){const f=await lookup.getFiles(peer);if(f.length)return {m,files:f,shared:true,source:peer};}return {m,files:[],shared:false};}));const complete=resolved.filter(x=>x.files.length).length,missing=resolved.length-complete;target.innerHTML=`<div class="list-item material-trace-summary"><strong>Rastreabilidade de materiais: ${complete}/${resolved.length} com certificado</strong><span class="badge ${missing?'OnHold':'Completed'}">${missing?`${missing} pendência(s) documental(is)`:'Documentação completa'}</span></div>`+resolved.map(({m,files,shared})=>{const hasCert=files.length>0;const sharedFrom=shared?`<small class="muted">Certificado reutilizado para o mesmo Heat Number.</small>`:'';const certLinks=files.map(f=>`<div class="file-entry"><a class="file-link" href="${escapeAssetText(f.url)}" target="_blank" rel="noopener" onclick="event.preventDefault();previewAttachment('${escapeAssetText(f.url)}','${escapeAssetText(f.fileName||'')}','${escapeAssetText(f.contentType||'')}')">${escapeAssetText(f.fileName||'Certificado')}</a>${shared?'':'<button class="btn sm danger" onclick="deleteAttachment(\''+escapeAssetText(f.id)+'\')">Excluir</button>'}</div>`).join('');return `<div class="list-item"><strong>${escapeAssetText(m.materialName||'Material')}</strong><span>${escapeAssetText(m.specification||'')} · Heat ${escapeAssetText(m.heatNumber||'—')} · Qtde ${escapeAssetText(m.quantity||'—')}</span><span class="badge ${hasCert?'Completed':'OnHold'}">${hasCert?(shared?'Certificado reutilizado pelo Heat':'Certificado vinculado'):'CERTIFICADO PENDENTE'}</span>${sharedFrom}<div>${certLinks}</div><div class="toolbar" style="margin-top:6px;display:flex;gap:8px;flex-wrap:wrap">
<button class="btn sm" onclick="uploadMaterialCertificate('${m.id}')">${hasCert?'Adicionar/atualizar certificado':'Anexar certificado de qualidade'}</button>
${typeof isReadonly==='function'&&isReadonly()?'':`<button class="btn sm danger" onclick="deleteOrderMaterial('${m.id}','${id}')">Excluir material</button>`}
</div></div>`;}).join('')||'<small class="muted">Nenhum material nesta OP</small>';}

async function addMaterialToOrder(orderId){document.getElementById('modalContent').innerHTML=`<h2>Adicionar material</h2><div class="form-group"><label>Nome / descrição</label><input id="mat-name" /></div><div class="form-group"><label>Especificação / grade</label><input id="mat-spec" /></div><div class="form-group"><label>Heat Number / lote</label><input id="mat-heat" /></div><div class="form-group"><label>Quantidade</label><input id="mat-qty" /></div><div class="form-actions"><button class="btn" onclick="closeModal()">Cancelar</button><button class="btn primary" onclick="submitMaterialToOrder('${orderId}')">Salvar</button></div>`;document.getElementById('modal').classList.remove('hidden');}
async function submitMaterialToOrder(orderId){const materialName=document.getElementById('mat-name')?.value?.trim();if(!materialName){toast('Informe o material',false);return;}const specification=document.getElementById('mat-spec')?.value||'';const heatNumber=document.getElementById('mat-heat')?.value?.trim()||'';const quantity=document.getElementById('mat-qty')?.value||'';if(!heatNumber){toast('Heat Number é obrigatório para rastreabilidade.',false);document.getElementById('mat-heat')?.focus();return;}try{setLoading(true);await api('/api/custom-records/order-material',{method:'POST',body:JSON.stringify({id:crypto.randomUUID(),parentId:orderId,materialName,specification,heatNumber,quantity})});closeModal();toast('Material adicionado');loadMaterials();logAudit('material_adicionado',orderId,materialName);}catch(e){toast(e.message,false);}finally{setLoading(false);}}

async function deleteOrderMaterial(recordId, orderId){
  if(typeof assertCanWrite==='function' && !assertCanWrite()) return;
  if(!(await modalConfirm('Excluir este material da OP? Os certificados anexados a este registro também serão removidos.','Excluir material'))) return;
  try{
    setLoading(true);
    // remove anexos vinculados a este material
    try{
      const files=await api('/api/attachments/order-material/'+encodeURIComponent(recordId));
      for(const f of (files||[])){
        const fid=f.id||f.Id;
        if(fid) await api('/api/attachments/'+encodeURIComponent(fid),{method:'DELETE'});
      }
    }catch(_){ /* pode não haver anexos */ }
    await api('/api/custom-records/order-material/'+encodeURIComponent(recordId),{method:'DELETE'});
    if(typeof _heatCertificateLookupCache!=='undefined') _heatCertificateLookupCache=null;
    toast('Material excluído da OP');
    if(typeof logAudit==='function') logAudit('material_excluido', orderId, recordId);
    if(orderId && typeof renderOrderMaterials==='function') await renderOrderMaterials(orderId);
    // atualiza aba Materiais se estiver montada
    if(document.getElementById('materialsList') && typeof loadMaterials==='function'){
      try{ await loadMaterials(); }catch(_){}
    }
  }catch(e){
    toast(e.message||'Erro ao excluir material', false);
  }finally{
    setLoading(false);
  }
}
function uploadMaterialCertificate(id){const input=document.createElement('input');input.type='file';input.accept='.pdf,.jpg,.jpeg,.png';input.onchange=async()=>{if(!input.files[0])return;try{await uploadFile('material',id,'certificado',input.files[0]);_heatCertificateLookupCache=null;toast('Certificado anexado');loadMaterials();}catch(e){toast(e.message,false);}};input.click();}
const dataBookDocCategories=[
 {key:'indice',label:'Índice',folder:'00 - INDICE'},
 {key:'proposta-tecnica-comercial',label:'Proposta técnica comercial',folder:'01 - PROPOSTA TECNICA COMERCIAL'},
 {key:'desenho-projeto',label:'Desenho de projeto',folder:'02 - DESENHO DE PROJETO'},
 {key:'memorial-calculo',label:'Memorial de cálculo (se possuir)',folder:'03 - MEMORIAL DE CALCULO'},
 {key:'eps-rqs-cqs-soldador',label:'EPS / RQPS / CQS do soldador',folder:'04 - EPS RQPS CQS DO SOLDADOR'},
 {key:'calibracao-maquina-solda',label:'Relatório de calibração da máquina de solda',folder:'05 - CALIBRACAO MAQUINA DE SOLDA'},
 {key:'certificados-materiais',label:'Certificados de materiais',folder:'06 - CERTIFICADOS DE MATERIAIS'},
 {key:'consumiveis-solda',label:'Certificado de consumíveis de solda',folder:'07 - CERTIFICADO CONSUMIVEIS DE SOLDA'},
 {key:'relatorio-dimensional',label:'Relatório dimensional',folder:'08 - RELATORIO DIMENSIONAL'},
 {key:'relatorio-lp',label:'Relatório de LP (se possuir)',folder:'09 - RELATORIO DE LP'},
 {key:'relatorio-hidrostatico',label:'Relatório hidrostático (se possuir)',folder:'10 - RELATORIO HIDROSTATICO'},
 {key:'relatorio-pneumatico',label:'Relatório pneumático (se possuir)',folder:'11 - RELATORIO PNEUMATICO'},
 {key:'certificado-garantia',label:'Certificado de garantia',folder:'12 - CERTIFICADO DE GARANTIA'},
 {key:'art-obra-servico',label:'ART de obra ou serviço (se possuir)',folder:'13 - ART DE OBRA OU SERVICO'},
 {key:'art-projeto',label:'ART de projeto (se possuir)',folder:'14 - ART DE PROJETO'}
];





async function loadDataBookDocuments(){
  try{
    setLoading(true);
    const orders = await api('/api/production-orders');
    const states = await api('/api/custom-records/archive-state');
    const closedIds = new Set(states.filter(st => st.status==='closed').map(st => st.parentId));
    const removedCompleted = await api('/api/custom-records/completed-hidden');
    const removedIds = new Set(removedCompleted.map(st => st.parentId));
    const activeOrders = orders.filter(o => !closedIds.has(o.id) && !removedIds.has(o.id) && !isNotStarted(o));
    const host = document.getElementById('databookDocsList');
    if(!host) return;
    const expandedTitles = captureExpandedOrderCards(host);
    const modelsCache = {};
    for(const o of activeOrders){
      modelsCache[o.id] = await getOrderDataBookModel(o.id);
    }
    const globalTpls = listDataBookTemplates();
    const tplNames = Object.keys(globalTpls);

    // Pre-render structure
    host.innerHTML = activeOrders.map(o => {
      const model = modelsCache[o.id] || {name:'padrao', keys:dataBookDocCategories.map(c=>c.key)};
      const keys = new Set(model.keys || []);
      const opts = [
        `<option value="padrao"${model.name==='padrao'?' selected':''}>Padrão (todas as pastas)</option>`
      ].concat(tplNames.map(n => `<option value="${n}" ${model.name===n?'selected':''}>${n}</option>`)).join('')
        + `<option value="__manage__">⚙ Gerenciar modelos…</option>`;
      const cats = dataBookDocCategories.filter(c => keys.has(c.key));
      return `<details class="tf-acc databook-op" data-db-status="pending" data-db-pct="0" id="db-op-${o.id}">
        <summary>
          <div class="db-summary-line">
            <strong>${o.orderNumber} · <span class="project-work-badge ${o.projectWork==='PRL'?'prl':'prt'}">${o.projectWork||'Obra —'}</span> · ${o.productDescription||o.productCode||''}</strong>
            <span class="db-pct-badge" id="db-badge-${o.id}">—</span>
          </div>
          <span class="muted">${o.customerName||''}</span>
        </summary>
        <div class="tf-acc-body">
          <div class="toolbar-filters" style="margin-bottom:12px">
            <label class="muted" style="font-size:12px">Modelo desta OP</label>
            <select id="db-model-${o.id}" onchange="onOrderDataBookModelChange('${o.id}',this.value)">${opts}</select>
            <button class="btn sm primary" onclick="downloadDataBookZip('${o.id}')">Baixar Data Book ZIP</button>
          </div>
          <div class="db-progress" id="db-prog-${o.id}">
            <strong>Documentação:</strong> calculando…
            <div class="bar"><span style="width:0%"></span></div>
            <div class="db-missing muted" id="db-missing-${o.id}"></div>
          </div>
          <div class="db-checklist" id="db-check-${o.id}"></div>
          <div id="db-cats-${o.id}">
            ${cats.map(c => `
              <section class="panel databook-doc-category" data-cat="${c.key}" id="db-sec-${o.id}-${c.key}">
                <div class="db-cat-head">
                  <h4>${c.label}</h4>
                  <span class="db-cat-status" id="db-st-${o.id}-${c.key}">—</span>
                </div>
                <button class="btn sm" onclick="uploadDataBookDoc('${o.id}','${c.key}')">+ Anexar arquivo(s)</button>
                <div id="dbdocs-${o.id}-${c.key}" class="list"></div>
                <div id="dbauto-${o.id}-${c.key}" class="list"></div>
              </section>`).join('') || '<div class="empty-state"><strong>Nenhuma pasta neste modelo</strong>Escolha outro modelo ou edite as pastas.</div>'}
          </div>
        </div>
      </details>`;
    }).join('') || emptyState('Nenhuma OP','OPs não iniciadas ou encerradas não aparecem aqui.');

    restoreExpandedOrderCards(host, expandedTitles);

    let sumComplete=0, sumIncomplete=0, sumEmpty=0, sumPct=0, counted=0;

    for(const o of activeOrders){
      const model = modelsCache[o.id];
      const keys = new Set(model.keys || []);
      let filled=0, total=0;
      const missing=[];
      for(const c of dataBookDocCategories){
        if(!keys.has(c.key)) continue;
        total++;
        await renderDataBookDocAttachments(o.id, c.key, `dbdocs-${o.id}-${c.key}`);
        await renderLinkedDataBookFiles(o.id, c.key, `dbauto-${o.id}-${c.key}`);
        const a = document.getElementById(`dbdocs-${o.id}-${c.key}`);
        const b = document.getElementById(`dbauto-${o.id}-${c.key}`);
        const has = (a && a.querySelector('.list-item, .file-link, .file-entry')) || (b && b.querySelector('.list-item, .file-link, .file-entry'));
        const st = document.getElementById(`db-st-${o.id}-${c.key}`);
        const sec = document.getElementById(`db-sec-${o.id}-${c.key}`);
        if(has){
          filled++;
          if(st){ st.textContent='OK'; st.className='db-cat-status ok'; }
          if(sec) sec.classList.add('has-files');
        } else {
          missing.push(c.label);
          if(st){ st.textContent='Falta'; st.className='db-cat-status missing'; }
          if(sec) sec.classList.add('is-empty');
        }
      }
      const pct = total ? Math.round(filled*100/total) : 0;
      sumPct += pct; counted++;
      if(total===0 || filled===0) sumEmpty++;
      else if(pct>=100) sumComplete++;
      else sumIncomplete++;

      const prog = document.getElementById('db-prog-'+o.id);
      if(prog){
        const tone = pct>=100 ? 'ok' : pct===0 ? 'bad' : 'warn';
        prog.innerHTML = `<strong>Documentação:</strong> ${filled}/${total} pastas com arquivo (${pct}%)
          <div class="bar"><span class="${tone}" style="width:${pct}%"></span></div>
          <div class="db-missing muted" id="db-missing-${o.id}">${missing.length? ('Faltam: '+missing.slice(0,6).join(', ')+(missing.length>6?'…':'')) : 'Todas as pastas do modelo possuem arquivo.'}</div>`;
      }
      try{ if(typeof paintDataBookChecklistFromDom==='function') paintDataBookChecklistFromDom(o.id); }catch(_){}
      const badge = document.getElementById('db-badge-'+o.id);
      if(badge){
        badge.textContent = pct+'%';
        badge.className = 'db-pct-badge ' + (pct>=100?'ok':pct===0?'empty':'partial');
      }
      const details = document.getElementById('db-op-'+o.id);
      if(details){
        details.dataset.dbPct = String(pct);
        details.dataset.dbStatus = pct>=100 ? 'complete' : (filled===0 ? 'empty' : 'incomplete');
      }
    }

    // Summary cards
    const avg = counted ? Math.round(sumPct/counted) : 0;
    const summary = document.getElementById('databookSummaryCards');
    if(summary){
      summary.innerHTML = `
        <div class="card"><div class="label">OPs em documentação</div><div class="value">${counted}</div></div>
        <div class="card success"><div class="label">Completas (100%)</div><div class="value">${sumComplete}</div></div>
        <div class="card hold"><div class="label">Incompletas</div><div class="value">${sumIncomplete}</div></div>
        <div class="card ${sumEmpty?'warning':''}"><div class="label">Sem documentos</div><div class="value">${sumEmpty}</div></div>
        <div class="card"><div class="label">Média de conclusão</div><div class="value">${avg}%</div>
          <div class="progress-bar"><div class="progress-fill ${avg>=80?'ok':avg>=40?'warn':'bad'}" style="width:${avg}%"></div></div>
        </div>`;
    }

    filterDataBookDocsByStatus();
  }catch(e){
    toast('Erro ao carregar documentos do Data Book: '+e.message, false);
  }finally{
    setLoading(false);
    enhanceAttachmentLinks('databookDocsList');
  }
}

function filterDataBookDocsByStatus(){
  const sel = document.getElementById('databookStatusFilter');
  const mode = sel ? sel.value : '';
  document.querySelectorAll('#databookDocsList details.databook-op').forEach(el => {
    const st = el.dataset.dbStatus || '';
    el.style.display = (!mode || st===mode) ? '' : 'none';
  });
}


async function onOrderDataBookModelChange(orderId,value){if(value==='__manage__'){openManageDataBookTemplates(orderId);const sel=document.getElementById('db-model-'+orderId);if(sel){const m=await getOrderDataBookModel(orderId);sel.value=m.name||'padrao';}return;}if(value==='padrao'){const keys=dataBookDocCategories.map(c=>c.key);await setOrderDataBookModel(orderId,'padrao',keys);toast('Modelo Padrão aplicado a esta OP');logAudit('databook_modelo',orderId,'padrao');await loadDataBookDocuments();return;}const tpls=listDataBookTemplates();const keys=tpls[value];if(!keys){toast('Modelo não encontrado',false);return;}await setOrderDataBookModel(orderId,value,keys);toast('Modelo "'+value+'" aplicado a esta OP');logAudit('databook_modelo',orderId,value);await loadDataBookDocuments();}
function openManageDataBookTemplates(orderId){const tpls=listDataBookTemplates();const names=Object.keys(tpls);const list=names.map(n=>`<div class="list-item" style="display:flex;justify-content:space-between;align-items:center;gap:8px"><strong>${n}</strong><span>${(tpls[n]||[]).length} pastas</span><span><button class="btn sm" onclick="editDataBookTemplate('${n}','${orderId||''}')">Editar</button><button class="btn sm danger" onclick="removeDataBookTemplate('${n}','${orderId||''}')">Excluir</button></span></div>`).join('')||'<div class="list-item">Nenhum modelo salvo</div>';document.getElementById('modalContent').innerHTML=`<h2>Modelos de Data Book</h2><p class="muted">Modelos reutilizáveis. Ao aplicar em uma OP, a escolha fica salva para aquela OP.</p><div class="list">${list}</div><div class="form-actions"><button class="btn primary" onclick="editDataBookTemplate('','${orderId||''}')">+ Novo modelo</button><button class="btn" onclick="closeModal();loadDataBookDocuments()">Fechar</button></div>`;document.getElementById('modal').classList.remove('hidden');}
function editDataBookTemplate(name,orderId){const tpls=listDataBookTemplates();const keys=name&&tpls[name]?tpls[name]:dataBookDocCategories.map(c=>c.key);const checks=dataBookDocCategories.map(c=>`<label style="display:flex;align-items:center;gap:8px;margin:6px 0"><input type="checkbox" class="db-cat-check" value="${c.key}" ${keys.includes(c.key)?'checked':''}> ${c.label}</label>`).join('');document.getElementById('modalContent').innerHTML=`<h2>${name?'Editar modelo':'Novo modelo'}</h2><div class="form-group"><label>Nome do modelo</label><input id="dbTplName" value="${name||''}" placeholder="Ex.: Sem LP e Hidro" /></div><div style="max-height:45vh;overflow:auto;margin:12px 0">${checks}</div><div class="form-actions"><button class="btn" onclick="openManageDataBookTemplates('${orderId||''}')">Voltar</button><button class="btn primary" onclick="saveEditedDataBookTemplate('${name||''}','${orderId||''}')">${name?'Salvar alterações':'Criar modelo'}</button></div>`;}
function saveEditedDataBookTemplate(originalName,orderId){const name=(document.getElementById('dbTplName')?.value||'').trim();if(!name){toast('Informe o nome do modelo',false);return;}const keys=[...document.querySelectorAll('.db-cat-check:checked')].map(el=>el.value);if(!keys.length){toast('Marque ao menos uma pasta',false);return;}if(originalName&&originalName!==name){deleteDataBookTemplate(originalName);}saveDataBookTemplate(name,keys);toast(originalName?'Modelo atualizado':'Modelo criado');openManageDataBookTemplates(orderId);}
async function removeDataBookTemplate(name,orderId){if(!(await modalConfirm('Excluir o modelo "'+name+'"? OPs que já usam este modelo mantêm a seleção de pastas atual.','Excluir modelo')))return;deleteDataBookTemplate(name);toast('Modelo excluído');openManageDataBookTemplates(orderId);}
async function downloadDataBookZip(orderId){const model=await getOrderDataBookModel(orderId);let url=`/api/databook-documents/${orderId}/zip`;if(model.name!=='padrao'&&model.keys&&model.keys.length){const ordered=dataBookDocCategories.map(c=>c.key).filter(k=>model.keys.includes(k));url+=`?categories=${encodeURIComponent(ordered.join(','))}`;}const a=document.createElement('a');a.href=url;a.download='';document.body.appendChild(a);a.click();a.remove();toast('Gerando Data Book...');logAudit('databook_gerado',orderId,model.name||'padrao');}

async function renderLinkedDataBookFiles(orderId,category,targetId){const target=document.getElementById(targetId);if(!target)return;try{let files=[],title='Arquivos já cadastrados';if(category==='certificados-materiais'){const materials=await api('/api/custom-records/order-material?parentId='+encodeURIComponent(orderId));for(const m of materials){const a=await api(`/api/attachments/material/${encodeURIComponent(m.id)}?category=certificado`);files.push(...a.map(f=>({...f,sourceLabel:m.materialName||m.description||'Material'})));}title='Certificados anexados aos materiais';}else if(category==='eps-rqs-cqs-soldador'){const welders=await api('/api/custom-records/order-welder?parentId='+encodeURIComponent(orderId));for(const w of welders){const a=await api(`/api/attachments/order-welder/${encodeURIComponent(w.id)}`);files.push(...a.filter(f=>['EPS','RQPS','CQS'].includes(String(f.category).toUpperCase())).map(f=>({...f,sourceLabel:w.welderName||w.welderCode||'Soldador'})));}title='EPS / RQPS / CQS já anexados aos soldadores';}else if(category==='relatorio-lp'){const reports=await api('/api/lp-reports');for(const r of reports.filter(x=>x.parentId===orderId)){const a=await api(`/api/attachments/lp-report/${encodeURIComponent(r.id)}`);files.push(...a.map(f=>({...f,sourceLabel:r.reportNumber||'Relatório LP'})));}title='Arquivos e imagens anexados aos relatórios de LP';}if(files.length){target.innerHTML=`<section class="panel"><h4>${title} (automático)</h4>${files.map(f=>`<div class="list-item"><a class="file-link" href="${f.url}" target="_blank" rel="noopener" onclick="event.preventDefault();previewAttachment('${f.url}','${(f.fileName||'').replace(/\\/g,'\\\\').replace(/'/g,'\\\'')}','${f.contentType||''}')">${f.fileName}</a><span>${f.sourceLabel||''}</span><button class="btn sm danger" onclick="deleteLinkedDataBookAttachment('${f.id}','${orderId}','${category}','${targetId}')">Excluir anexo</button></div>`).join('')}</section>`;}else target.innerHTML='';}catch(e){target.innerHTML='<small class="muted">Não foi possível carregar os arquivos vinculados automaticamente.</small>';console.warn('Erro ao listar anexos vinculados do Data Book',e);}}
function uploadDataBookDoc(orderId,category){const input=document.createElement('input');input.type='file';input.multiple=true;input.accept='.pdf,.doc,.docx,.xls,.xlsx,.jpg,.jpeg,.png';input.onchange=async()=>{if(!input.files?.length)return;try{for(const f of input.files)await uploadFile('databook-docs',orderId,category,f);toast('Documento(s) anexado(s)');logAudit('documento_anexado',orderId,category||'');loadDataBookDocuments();loadDataBooks();refreshCurrentView();}catch(e){toast(e.message,false);}};input.click();}
async function renderDataBookDocAttachments(orderId,category,targetId){try{const files=await api(`/api/attachments/databook-docs/${orderId}?category=${encodeURIComponent(category)}`),target=document.getElementById(targetId);if(!target)return;target.innerHTML=files.map(f=>`<div class="list-item"><a class="file-link" href="${f.url}" target="_blank" rel="noopener" onclick="event.preventDefault();previewAttachment('${f.url}','${(f.fileName||'').replace(/\\/g,'\\\\').replace(/'/g,'\\\'')}','${f.contentType||''}')">${f.fileName}</a><span>${f.uploadedAt?new Date(f.uploadedAt).toLocaleString('pt-BR'):''}</span><button class="btn sm danger" onclick="deleteDataBookDoc('${f.id}','${orderId}','${category}')">Excluir</button></div>`).join('')||'<small class="muted">Nenhum arquivo anexado.</small>';}catch(e){toast(e.message,false);}}
async function deleteDataBookDoc(id,orderId,category){if(!(await modalConfirm('Excluir este documento?')))return;try{await api(`/api/attachments/${id}`,{method:'DELETE'});toast('Documento excluído');renderDataBookDocAttachments(orderId,category,`dbdocs-${orderId}-${category}`);loadDataBooks();}catch(e){toast(e.message,false);}}
async function deleteLinkedDataBookAttachment(id,orderId,category,targetId){if(!(await modalConfirm('Excluir permanentemente este anexo da sua origem? Ele também deixará de aparecer no Data Book.')))return;try{await api(`/api/attachments/${id}`,{method:'DELETE'});toast('Anexo excluído');await renderLinkedDataBookFiles(orderId,category,targetId);loadDataBooks();}catch(e){toast(e.message,false);}}
async function loadDataBooks(){
  try{
    const orders = await api('/api/production-orders');
    const hidden = await api('/api/custom-records/databook-hidden');
    const hiddenIds = new Set(hidden.map(r => r.parentId));
    const available = orders.filter(o => !hiddenIds.has(o.id));
    const host = document.getElementById('databooksList');
    if(!host) return;

    let ready=0, partial=0;
    const parts = [];
    for(const o of available){
      const model = await getOrderDataBookModel(o.id);
      const keys = new Set(model.keys || dataBookDocCategories.map(c=>c.key));
      let filled=0, total=0;
      let _st=null;
      try{ if(typeof getDataBookStats==='function') _st=await getDataBookStats(o.id); }catch(_){}
      if(_st){ filled=_st.filled; total=_st.total; }
      else for(const c of dataBookDocCategories){
        if(!keys.has(c.key)) continue;
        total++;
        try{
          const files = await api(`/api/attachments/databook-docs/${o.id}?category=${encodeURIComponent(c.key)}`);
          if(files && files.length) filled++;
        }catch(_){}
      }
      const pct = total ? Math.round(filled*100/total) : 0;
      if(pct>=100) ready++; else if(filled>0) partial++;
      const tone = pct>=100 ? 'ok' : pct===0 ? 'empty' : 'partial';
      parts.push(`
        <div class="list-item db-ready-item">
          <div class="db-summary-line">
            <strong>${o.orderNumber} · ${o.productDescription||o.productCode||''}</strong>
            <span class="db-pct-badge ${tone}">${pct}%</span>
          </div>
          <span>${o.customerName||'Cliente não informado'} · Modelo: <strong>${model.name==='padrao'?'Padrão':model.name}</strong> · ${filled}/${total} pastas</span>
          <div class="toolbar" style="margin-top:8px">
            <button class="btn sm primary" onclick="downloadDataBookZip('${o.id}')">Download ZIP</button>
            <button class="btn sm" onclick="document.querySelector('.nav-btn[data-view=databookdocs]')?.click()">Completar docs</button>
            <button class="btn sm danger" onclick="deleteDataBook('${o.id}')">Excluir da lista</button>
          </div>
        </div>`);
    }
    host.innerHTML = parts.join('') || emptyState('Nenhum Data Book disponível','Quando houver OPs documentadas, os ZIPs aparecerão aqui.');

    const cards = document.getElementById('databooksReadyCards');
    if(cards){
      cards.innerHTML = `
        <div class="card"><div class="label">OPs na lista</div><div class="value">${available.length}</div></div>
        <div class="card success"><div class="label">Prontas (100%)</div><div class="value">${ready}</div></div>
        <div class="card hold"><div class="label">Parciais</div><div class="value">${partial}</div></div>`;
    }
  }catch(e){
    toast(e.message, false);
  }
}


async function deleteDataBook(orderId){if(!(await modalConfirm('Excluir definitivamente este Data Book da lista? A OP e seus documentos de origem serão preservados.')))return;try{await api('/api/custom-records/databook-hidden',{method:'POST',body:JSON.stringify({id:`databook-hidden-${orderId}`,parentId:orderId,deletedAt:new Date().toISOString()})});toast('Data Book excluído da lista');loadDataBooks();}catch(e){toast(e.message,false);}}
async function loadLpReports(){try{const orders=await api('/api/production-orders'),reports=await api('/api/lp-reports'),hidden=await api('/api/custom-records/section-hidden'),states=await api('/api/custom-records/archive-state'),removed=hidden.filter(r=>r.section==='lp'),permanent=await api('/api/custom-records/section-hidden-permanent');const visible=orders.filter(o=>!removed.some(r=>r.parentId===o.id)&&!permanent.some(r=>r.parentId===o.id&&r.section==='lp')&&!states.some(st=>st.parentId===o.id&&st.status==='closed')&&!isNotStarted(o));const lpHost=document.getElementById('lpOrdersList');const expandedTitles=captureExpandedOrderCards(lpHost);lpHost.innerHTML=visible.map(o=>{const rs=reports.filter(x=>x.parentId===o.id);return `<details class="tf-acc"><summary><strong>${o.orderNumber} · <span class="project-work-badge ${o.projectWork==='PRL'?'prl':'prt'}">${o.projectWork||'Obra —'}</span> · ${o.productDescription||o.productCode}</strong> <span class="muted">${o.customerName||'Cliente não informado'}</span></summary><div class="tf-acc-body"><button class="btn sm primary" onclick="createLpReport('${o.id}')">+ Relatório LP</button><button class="btn sm success" onclick="archiveOrderCategory('${o.id}','lp')">Arquivar OP concluída</button><button class="btn sm danger" onclick="hideOrderSection('${o.id}','lp',false)">Concluído · remover OP</button>${rs.map(r=>`<div class="sublist"><p>${r.reportNumber||'Relatório LP'} · ${r.date||''} · ${r.notes||''}</p><div id="lpfiles-${r.id}"></div><button class="btn sm" onclick="uploadLpImages('${r.id}')">Anexar imagens</button></div>`).join('')}</div></details>`;}).join('')||emptyState('Nenhuma OP em LP','OPs não iniciadas não aparecem aqui.');restoreExpandedOrderCards(lpHost,expandedTitles);for(const r of reports)await renderAttachments('lp-report',r.id,'image',`lpfiles-${r.id}`);if(removed.length)document.getElementById('lpOrdersList').innerHTML+=`<details class="list-item"><summary>OPs removidas desta seção (${removed.length})</summary>${removed.map(r=>`<div class="list-item">OP ${(orders.find(o=>o.id===r.parentId)?.orderNumber||r.parentId)}<button class="btn sm" onclick="restoreOrderSection('${r.id}')">Restaurar</button><button class="btn sm danger" onclick="deleteRemovedSection('${r.id}')">Excluir</button></div>`).join('')}</details>`;}catch(e){toast(e.message,false);}}
async function createLpReport(orderId){document.getElementById('modalContent').innerHTML=`<h2>Novo relatório LP</h2><div class="form-group"><label>Número do relatório</label><input id="lp-num" /></div><div class="form-group"><label>Data do ensaio</label><input id="lp-date" type="date" /></div><div class="form-group"><label>Observações</label><input id="lp-notes" /></div><div class="form-actions"><button class="btn" onclick="closeModal()">Cancelar</button><button class="btn primary" onclick="submitLpReport('${orderId}')">Salvar</button></div>`;document.getElementById('modal').classList.remove('hidden');}
async function submitLpReport(orderId){const reportNumber=document.getElementById('lp-num')?.value?.trim();if(!reportNumber){toast('Informe o número do relatório',false);return;}const date=document.getElementById('lp-date')?.value||'';const notes=document.getElementById('lp-notes')?.value||'';try{setLoading(true);await api('/api/custom-records/lp-report',{method:'POST',body:JSON.stringify({id:crypto.randomUUID(),parentId:orderId,reportNumber,date,notes})});closeModal();toast('Relatório criado');logAudit('lp_criado',orderId,reportNumber);loadLpReports();}catch(e){toast(e.message,false);}finally{setLoading(false);}}
function uploadLpImages(id){const input=document.createElement('input');input.type='file';input.multiple=true;input.accept='image/*';input.onchange=async()=>{try{for(const f of input.files)await uploadFile('lp-report',id,'image',f);toast('Imagens anexadas');loadLpReports();}catch(e){toast(e.message,false);}};input.click();}
async function deleteAttachment(id){if(!(await modalConfirm('Excluir este anexo?')))return;try{await api(`/api/attachments/${id}`,{method:'DELETE'});toast('Anexo removido');if(typeof _heatCertificateLookupCache!=='undefined')_heatCertificateLookupCache=null;refreshCurrentView();const detail=document.getElementById('orderDetail');if(detail&&!detail.classList.contains('hidden')){const openId=detail.dataset&&detail.dataset.orderId;const matHost=document.querySelector('[id^="materials-"]');if(matHost){const oid=matHost.id.replace('materials-','');if(oid&&typeof renderOrderMaterials==='function')renderOrderMaterials(oid);}}}catch(e){toast(e.message,false);}}
function refreshCurrentView(){const active=document.querySelector('.nav-btn.active');if(active)loadView(active.dataset.view);}
async function archiveOrderCategory(orderId,category){const categoryLabel={materials:'Certificados de materiais',lp:'Relatórios de LP',welding:'Processos e documentação de soldagem'}[category];if(!(await modalConfirm(`Arquivar ${categoryLabel} desta OP? O arquivamento será acumulado e a OP continuará disponível nas outras áreas.`)))return;try{let items=[];if(category==='materials'){const materials=await api('/api/custom-records/order-material?parentId='+encodeURIComponent(orderId));for(const m of materials){const files=await api(`/api/attachments/material/${m.id}`);items.push({material:m,files});}const consumables=await api(`/api/attachments/databook-docs/${orderId}?category=consumiveis-solda`);if(consumables.length)items.push({consumables:true,files:consumables});}
if(category==='lp'){const reports=await api('/api/lp-reports');for(const r of reports.filter(x=>x.parentId===orderId)){const files=await api(`/api/attachments/lp-report/${r.id}?category=image`);items.push({report:r,files});}}
if(category==='welding'){const welders=await api('/api/custom-records/order-welder?parentId='+encodeURIComponent(orderId));for(const w of welders){const files=await api(`/api/attachments/order-welder/${w.id}`);items.push({welder:w,files});}}
if(!items.length){toast('Não há registros nesta categoria para arquivar',false);return;}const orders=await api('/api/production-orders'),order=orders.find(x=>x.id===orderId);const entry={id:crypto.randomUUID(),parentId:orderId,category,categoryLabel,orderNumber:order?.orderNumber||orderId,archivedAt:new Date().toISOString(),items};await api('/api/custom-records/archive-entry',{method:'POST',body:JSON.stringify(entry)});await api('/api/custom-records/archive-state',{method:'POST',body:JSON.stringify({id:orderId,parentId:orderId,status:'archived',updatedAt:new Date().toISOString()})});toast(`${categoryLabel} arquivados na OP`);loadCompletedOrders();refreshCurrentView();}catch(e){toast('Erro ao arquivar: '+e.message,false);}}
async function removeCompletedOrderFromList(orderId){if(!(await modalConfirm('Remover esta OP da lista de OPs concluídas? O Data Book e todos os documentos serão preservados.')))return;try{await api('/api/custom-records/completed-hidden',{method:'POST',body:JSON.stringify({id:orderId,parentId:orderId,removedAt:new Date().toISOString()})});toast('OP removida da lista de concluídas; Data Book preservado');loadCompletedOrders();loadDataBookDocuments();loadDataBooks();}catch(e){toast(e.message,false);}}
async function loadCompletedOrders(){try{const orders=await api('/api/production-orders'),entries=await api('/api/custom-records/archive-entry'),states=await api('/api/custom-records/archive-state');const host=document.getElementById('completedOrdersList');if(!host)return;const hiddenCompleted=await api('/api/custom-records/completed-hidden');const hiddenIds=new Set(hiddenCompleted.map(r=>r.parentId));const completed=orders.filter(o=>o.status==='Completed'&&!hiddenIds.has(o.id)&&!states.some(st=>st.parentId===o.id&&st.status==='reopened')); host.innerHTML=completed.map(o=>{const records=entries.filter(e=>e.parentId===o.id);const groups={materials:[],lp:[],welding:[]};for(const e of records)if(groups[e.category])groups[e.category].push(e);return `<details class="list-item archive-op"><summary><strong>${o.orderNumber} · <span class="project-work-badge ${o.projectWork==='PRL'?'prl':'prt'}">${o.projectWork||'Obra —'}</span> · ${o.productDescription||o.productCode}</strong><span>${o.customerName||'Cliente —'} · ${o.purchaseOrder||'OC —'} · ${records.length} arquivamento(s)</span></summary><div class="sublist"><button class="btn sm danger" onclick="removeCompletedOrderFromList('${o.id}')">Excluir OP concluída</button>${states.some(st=>st.parentId===o.id&&st.status==='closed')?`<span class="badge Completed">OP ENCERRADA · BLOQUEADA</span>`:`<button class="btn sm success" onclick="closeCompletedOrder('${o.id}')">Encerrar OP · bloquear edição</button><button class="btn sm warning" onclick="reopenOrderArchive('${o.id}')">Reabrir OP para edição</button>`}${Object.entries(groups).map(([cat,arr])=>arr.length?`<section><h4>${({materials:'Certificados de materiais',lp:'Relatórios de LP',welding:'Soldagem e qualificação'})[cat]}</h4>${arr.map(e=>`<details class="archive-entry"><summary>${datePt(e.archivedAt?.slice(0,10))} · ${e.categoryLabel||cat}</summary><div class="sublist">${renderArchiveItems(e)}${!states.some(st=>st.parentId===o.id&&st.status==='closed')?`<button class="btn sm danger" onclick="deleteArchiveEntry('${e.id}')">Excluir este arquivamento</button>`:''}</div></details>`).join('')}</section>`:'').join('')}</div></details>`;}).join('')||'<div class="list-item">Nenhuma OP com documentos arquivados.</div>';}catch(e){toast(e.message,false);}}
async function closeCompletedOrder(orderId){if(!(await modalConfirm('Encerrar definitivamente esta OP? Ela ficará bloqueada para edição.')))return;try{await api('/api/custom-records/archive-state',{method:'POST',body:JSON.stringify({id:orderId,parentId:orderId,status:'closed',updatedAt:new Date().toISOString()})});toast('OP encerrada e bloqueada');loadCompletedOrders();}catch(e){toast(e.message,false);}}
async function deleteArchiveEntry(id){if(!(await modalConfirm('Excluir somente este arquivamento? Os demais documentos da OP serão preservados.')))return;try{await api(`/api/custom-records/archive-entry/${id}`,{method:'DELETE'});toast('Arquivamento removido');loadCompletedOrders();}catch(e){toast(e.message,false);}}
function renderArchiveItems(entry){if(!entry.items?.length)return '<small class="muted">Nenhum registro encontrado no momento do arquivamento.</small>';return entry.items.map(it=>{const rec=it.material||it.report||it.welder;const files=it.files||[];const label=rec?.materialName||rec?.reportNumber||rec?.welderName||rec?.welderCode||'Registro';const detail=rec?.specification||rec?.heatNumber||rec?.notes||rec?.process||'';return `<div class="list-item"><strong>${it.consumables?'Certificados de consumíveis de solda':label}</strong><span>${detail}</span>${files.map(f=>`<a class="file-link" href="${f.url}" target="_blank" rel="noopener" onclick="event.preventDefault();previewAttachment('${f.url}','${(f.fileName||'').replace(/\\/g,'\\\\').replace(/'/g,'\\\'')}','${f.contentType||''}')">${f.fileName}</a>`).join('')}</div>`;}).join('');}
async function reopenOrderArchive(orderId){if(!(await modalConfirm('Reabrir esta OP para edição? Os arquivamentos anteriores continuarão preservados.')))return;try{await api(`/api/production-orders/${orderId}/reopen`,{method:'POST'});await api('/api/custom-records/archive-state',{method:'POST',body:JSON.stringify({id:orderId,parentId:orderId,status:'reopened',updatedAt:new Date().toISOString()})});toast('OP reaberta; status alterado para Em andamento e histórico preservado');document.getElementById('orderDetail')?.classList.add('hidden');loadCompletedOrders();loadOrders();refreshCurrentView();}catch(e){toast(e.message,false);}}
async function loadAtrasadasReport(){const host=document.getElementById('atrasadasReport');if(!host)return;host.textContent='Carregando...';try{const [orders,states,hidden]=await Promise.all([api('/api/production-orders'),api('/api/custom-records/archive-state'),api('/api/custom-records/completed-hidden')]);const hiddenIds=new Set(hidden.map(x=>x.parentId));const reopenedIds=new Set(states.filter(x=>x.status==='reopened').map(x=>x.parentId));const today=new Date();today.setHours(0,0,0,0);const late=orders.filter(o=>o.status!=='Completed'||reopenedIds.has(o.id)).filter(o=>!hiddenIds.has(o.id)).filter(o=>{const end=o.dateEnd?new Date(o.dateEnd+'T00:00:00'):null;return end&&!Number.isNaN(end.getTime())&&end<today;}).sort((a,b)=>new Date(a.dateEnd)-new Date(b.dateEnd));host.innerHTML=late.length?late.map(o=>{const due=new Date(o.dateEnd+'T00:00:00');const days=Math.floor((today-due)/86400000);return `<div class="list-item"><strong>${escapeAssetText(o.orderNumber||'OP')} · <span class="project-work-badge ${o.projectWork==='PRL'?'prl':'prt'}">${escapeAssetText(o.projectWork||'Obra —')}</span></strong><span>${escapeAssetText(o.productDescription||o.productCode||'')} · Prazo: ${datePt(o.dateEnd)} · <strong>${days} dia(s) de atraso</strong></span><button class="btn sm" onclick="showOrder('${o.id}')">Detalhes</button></div>`;}).join(''):`<div class="empty-state"><strong>Nenhuma OP atrasada</strong>Todas as OPs abertas estão dentro do prazo.</div>`;}catch(e){host.innerHTML=`<div class="empty-state"><strong>Não foi possível carregar o relatório</strong>${escapeAssetText(e.message||'Verifique a conexão e tente novamente.')}</div>`;toast('Erro no relatório de atrasos: '+e.message,false);}}
function exportAtrasadasCsv(){const host=document.getElementById('atrasadasReport');const items=Array.from(host?.querySelectorAll('.list-item')||[]).filter(x=>x.querySelector('button'));if(!items.length){toast('Não há OPs atrasadas para exportar.',false);return;}const rows=[['OP','Obra','Produto','Prazo','Dias de atraso']];for(const item of items){const strong=item.querySelector('strong')?.textContent||'',span=item.querySelector('span')?.textContent||'';const match=span.match(/Prazo:\s*([^·]+)\s*·\s*(\d+) dia\(s\) de atraso/);const obra=(strong.match(/\b(PRT|PRL)\b/)||[])[1]||'';rows.push([strong.replace(/\s*·\s*(PRT|PRL)\b/,''),obra,span.split('·')[0].trim(),match?.[1]?.trim()||'',match?.[2]||'']);}const csv=rows.map(r=>r.map(v=>`"${String(v).replace(/"/g,'""')}"`).join(';')).join('\n');const blob=new Blob(['\ufeff'+csv],{type:'text/csv;charset=utf-8'});const url=URL.createObjectURL(blob),a=document.createElement('a');a.href=url;a.download=`TankFlow_OPs_atrasadas_${new Date().toISOString().slice(0,10)}.csv`;a.click();setTimeout(()=>URL.revokeObjectURL(url),1000);}
function filterAuditLog(){const q=(document.getElementById('auditSearch')?.value||'').toLowerCase().trim();document.querySelectorAll('#auditLogList .audit-row').forEach(row=>{row.style.display=!q||row.textContent.toLowerCase().includes(q)?'':'none';});}
async function loadGlobalAudit(){const host=document.getElementById('auditLogList');if(!host)return;host.innerHTML='<small class="muted">Carregando auditoria…</small>';try{const records=await api('/api/custom-records/audit-log');const sorted=(records||[]).slice().sort((a,b)=>String(b.at||b.timestamp||'').localeCompare(String(a.at||a.timestamp||'')));host.innerHTML=sorted.map(a=>`<div class="list-item audit-row"><div><strong>${escapeAssetText(a.action||a.Action||'Alteração')}</strong><span>${escapeAssetText(a.user||a.User||'Usuário desconhecido')} · ${escapeAssetText(roleLabel(a.role||a.Role))} · ${formatDateTime(a.at||a.timestamp)}</span><small>${escapeAssetText(a.detail||a.Detail||a.path||a.method||'')}</small><small>Vínculo: ${escapeAssetText(a.parentId||'sistema')} · HTTP ${escapeAssetText(a.status||'—')}</small></div></div>`).join('')||emptyState('Nenhum registro de auditoria','Alterações realizadas no sistema aparecerão aqui.');filterAuditLog();}catch(e){host.innerHTML=emptyState('Falha ao carregar auditoria',escapeAssetText(e.message||''));}}
async function loadAdminUsers(){const host=document.getElementById('adminUsersList');if(!host)return;if(normalizedRole()!=='admin'){host.innerHTML=emptyState('Acesso restrito','Somente Admin pode gerenciar usuários.');return;}host.innerHTML='<small class="muted">Carregando usuários…</small>';try{const users=await api('/api/admin/users');host.innerHTML=users.map(u=>`<div class="list-item admin-user-row"><div><strong>${escapeAssetText(u.username)}</strong><span>Perfil: ${escapeAssetText(roleLabel(u.role))}</span></div><div class="actions"><button class="btn sm" onclick="editAdminUser('${encodeURIComponent(u.username)}','${escapeAssetText(u.role)}')">Editar perfil/senha</button><button class="btn sm danger" onclick="deleteAdminUser('${encodeURIComponent(u.username)}')">Excluir</button></div></div>`).join('')||emptyState('Nenhum usuário','Cadastre um usuário para começar.');}catch(e){host.innerHTML=emptyState('Falha ao carregar usuários',escapeAssetText(e.message||''));}}
function openAdminUserForm(username='',role='Operador',edit=false){if(normalizedRole()!=='admin'){toast('Acesso restrito ao Admin.',false);return;}const roleOptions=['Admin','Qualidade','Operador','Somente leitura'].map(r=>`<option ${r===role?'selected':''}>${r}</option>`).join('');document.getElementById('modalContent').innerHTML=`<h2>${edit?'Editar usuário':'Novo usuário'}</h2><div class="form-group"><label>Usuário</label><input id="adm-user-name" ${edit?'readonly':''} value="${escapeAssetText(username)}" maxlength="40" /></div><div class="form-group"><label>Perfil</label><select id="adm-user-role">${roleOptions}</select></div><div class="form-group"><label>${edit?'Nova senha (deixe vazio para manter)':'Senha'}</label><input type="password" id="adm-user-pass" autocomplete="new-password" minlength="6" /></div><div class="form-actions"><button class="btn" onclick="closeModal()">Cancelar</button><button class="btn primary" onclick="saveAdminUser(${edit?'true':'false'})">Salvar</button></div>`;document.getElementById('modal').classList.remove('hidden');}
function editAdminUser(encodedName,role){openAdminUserForm(decodeURIComponent(encodedName),roleLabel(role),true);}
async function saveAdminUser(edit){const username=document.getElementById('adm-user-name')?.value.trim(),role=document.getElementById('adm-user-role')?.value,password=document.getElementById('adm-user-pass')?.value||'';if(!username){toast('Informe o usuário.',false);return;}if(!edit&&password.length<6){toast('A senha deve ter pelo menos 6 caracteres.',false);return;}try{setLoading(true);if(edit){await api(`/api/admin/users/${encodeURIComponent(username)}`,{method:'PUT',body:JSON.stringify({role,password})});}else await api('/api/admin/users',{method:'POST',body:JSON.stringify({username,password,role})});closeModal();toast(edit?'Usuário atualizado':'Usuário criado');if(edit&&String(getSession()?.user||'').toLowerCase()===String(username).toLowerCase()){clearSession();requireAuth();}else loadAdminUsers();}catch(e){toast(e.message||'Erro ao salvar usuário',false);}finally{setLoading(false);}}
async function deleteAdminUser(encodedName){const username=decodeURIComponent(encodedName);if(!(await modalConfirm(`Excluir o usuário ${username}?`)))return;try{await api(`/api/admin/users/${encodeURIComponent(username)}`,{method:'DELETE'});toast('Usuário excluído');loadAdminUsers();}catch(e){toast(e.message,false);}}
function loadView(view){if(view==='dashboard')loadDashboard();if(view==='atrasadas')loadAtrasadasReport();setTimeout(()=>enhanceAttachmentLinks(document.querySelector('.view.active')),400);if(view==='orders')loadOrders();if(view==='completed')loadCompletedOrders();if(view==='opimage')loadOpImageBoard();if(view==='calibration')loadCalibrationEquipment();if(view==='maintenance')loadAssetCategories('machine-maintenance');if(view==='equipment-calibration')loadAssetCategories('equipment-calibration');if(view==='equipment-archive')loadEquipmentArchive();if(view==='welding')loadWelding();if(view==='materials'){loadMaterials();}if(view==='databookdocs')loadDataBookDocuments();if(view==='databooks')loadDataBooks();if(view==='lp')loadLpReports();if(view==='operator')loadOperatorFloor();if(view==='traceability')loadTraceabilityHome();if(view==='labor'){loadLaborRatesUI();loadLaborReport();}if(view==='pendencias')loadPendencias();if(view==='audit')loadGlobalAudit();if(view==='adminusers'&&normalizedRole()==='admin')loadAdminUsers();if(view==='procedures'&&typeof loadProcedures==='function')loadProcedures();}
function refreshAll(){const active=document.querySelector('.nav-btn.active');if(active)loadView(active.dataset.view);toast('Atualizado');}
async function resetOpForRework(orderId,opId){try{await api(`/api/production-orders/${orderId}/operations/${opId}/reset-rework`,{method:'POST'});toast('Operação liberada para retrabalho');showOrder(orderId);loadOrders();}catch(e){toast(e.message,false);}}


/* ===== OPERADOR — chão de fábrica ===== */
const TF_OPERATOR_KEY = 'tankflow_operator_v1';
let _operatorSelectedId = null;
let _operatorCache = [];

function getOperatorIdentity(){
  try { return localStorage.getItem(TF_OPERATOR_KEY) || ''; } catch { return ''; }
}
function saveOperatorIdentity(){
  const el = document.getElementById('operatorNameInput');
  const name = (el?.value || '').trim();
  if(!name){ toast('Informe o nome ou código do operador', false); return; }
  try { localStorage.setItem(TF_OPERATOR_KEY, name); } catch {}
  toast('Operador salvo neste aparelho: ' + name);
}
function ensureOperatorIdentity(){
  const name = getOperatorIdentity();
  const el = document.getElementById('operatorNameInput');
  if(el && !el.value) el.value = name;
  return name;
}

function operatorStatusOf(o, today){
  const start = o.dateStart ? new Date(o.dateStart + 'T00:00:00') : null;
  const end = o.dateEnd ? new Date(o.dateEnd + 'T00:00:00') : null;
  if(o.status === 'Completed') return {label:'Concluída', cls:'Completed'};
  if(start && !Number.isNaN(start.getTime()) && start > today) return {label:'Não iniciada', cls:'Draft'};
  if(end && !Number.isNaN(end.getTime()) && end < today) return {label:'Atrasada', cls:'OnHold'};
  return {label:'Em andamento', cls:'InProgress'};
}

async function loadOperatorFloor(){
  try{
    setLoading(true);
    ensureOperatorIdentity();
    const [orders, states, hiddenCompleted] = await Promise.all([
      api('/api/production-orders'),
      api('/api/custom-records/archive-state'),
      api('/api/custom-records/completed-hidden')
    ]);
    const hiddenIds = new Set((hiddenCompleted||[]).map(r => r.parentId));
    const reopenedIds = new Set((states||[]).filter(st => st.status==='reopened').map(st => st.parentId));
    const today = new Date(new Date().toDateString());
    _operatorCache = (orders||[])
      .filter(o => (o.status !== 'Completed' || reopenedIds.has(o.id)) && !hiddenIds.has(o.id))
      .map(o => ({...o, _st: operatorStatusOf(o, today)}));

    renderOperatorOrderList();
    if(_operatorSelectedId){
      const still = _operatorCache.find(o => o.id === _operatorSelectedId);
      if(still) await openOperatorOrder(_operatorSelectedId, false);
      else {
        _operatorSelectedId = null;
        const det = document.getElementById('operatorDetail');
        if(det){ det.classList.add('hidden'); det.innerHTML = ''; }
      }
    }
  }catch(e){
    toast('Erro ao carregar tela do operador: ' + e.message, false);
  }finally{
    setLoading(false);
  }
}

function filterOperatorOrders(){
  renderOperatorOrderList();
}

function renderOperatorOrderList(){
  const host = document.getElementById('operatorOrderList');
  if(!host) return;
  const q = (document.getElementById('operatorSearch')?.value || '').toLowerCase().trim();
  const work = document.getElementById('operatorWorkFilter')?.value || '';
  let list = _operatorCache.slice();
  if(work) list = list.filter(o => (o.projectWork||'') === work);
  if(q){
    list = list.filter(o =>
      [o.orderNumber, o.customerName, o.productCode, o.productDescription, o.projectWork]
        .join(' ').toLowerCase().includes(q)
    );
  }
  list.sort((a,b) => {
    const score = s => s._st.label === 'Atrasada' ? 0 : s._st.label === 'Em andamento' ? 1 : 2;
    return score(a) - score(b);
  });

  host.innerHTML = list.length ? list.map(o => `
    <button type="button" class="operator-order-card ${o.id===_operatorSelectedId?'selected':''} ${o._st.cls}"
      onclick="openOperatorOrder('${o.id}')">
      <div class="operator-order-top">
        <strong>${o.orderNumber || 'OP'}</strong>
        ${badge(o._st.cls)}
      </div>
      <div class="operator-order-mid">
        <span class="project-work-badge ${o.projectWork==='PRL'?'prl':'prt'}">${o.projectWork || 'Obra —'}</span>
        <span>${o.productDescription || o.productCode || '—'}</span>
      </div>
      <div class="operator-order-bot muted">
        ${o.customerName || 'Cliente —'} · Fim: ${datePt(o.dateEnd)}
      </div>
    </button>
  `).join('') : emptyState('Nenhuma OP ativa', 'Não há ordens disponíveis para apontamento.');
}

async function openOperatorOrder(orderId, scroll = true){
  _operatorSelectedId = orderId;
  renderOperatorOrderList();
  const det = document.getElementById('operatorDetail');
  if(!det) return;
  try{
    setLoading(true);
    const o = await api(`/api/production-orders/${orderId}`);
    const processes = await api('/api/custom-records/order-process?parentId=' + encodeURIComponent(orderId));
    const laborOp = await api('/api/custom-records/order-labor?parentId=' + encodeURIComponent(orderId)).catch(()=>[]);
    const orderStates = await api('/api/custom-records/archive-state');
    const isClosed = orderStates.some(st => st.parentId === orderId && st.status === 'closed');
    const meta = o.customMetadata || {};
    const notStarted = isNotStarted({ dateStart: (meta && (meta.dateStart || meta.DateStart)) || o.dateStart || o.plannedStartDate });
    const readOnly = isClosed || o.status === 'Completed' || notStarted || isReadonly();
    const opName = ensureOperatorIdentity();

    const processHtml = (processes||[]).length ? (processes||[]).map(p => {
      const done = p.status === 'Concluído';
      const approved = p.approval === 'Aprovado';
      const started = !!p.startedAt;
      return `<div class="operator-process ${done?'is-done':started?'is-running':''}">
        <div class="operator-process-info">
          <strong>${p.processName || 'Processo'}</strong>
          <span class="muted">${p.description || ''}</span>
          <span class="muted">Status: ${p.status || 'Pendente'} · ${p.approval || 'Não aprovado'}</span>
          <span class="muted">Início: ${formatDateTime(p.startedAt || p.createdAt)} · Fim: ${formatDateTime(p.endedAt)}</span>
        </div>
        <div class="operator-process-actions">
          ${!readOnly && !started ? `<button class="btn primary operator-btn" onclick="operatorStartProcess('${p.id}','${orderId}')">▶ Iniciar</button>` : ''}
          ${!readOnly && started && !done ? `<button class="btn success operator-btn" onclick="operatorCompleteProcess('${p.id}','${orderId}')">✓ Concluir</button>` : ''}
          ${!readOnly && done && !approved ? `<button class="btn operator-btn" onclick="operatorApproveProcess('${p.id}','${orderId}')">Aprovar</button>` : ''}
          ${done && approved ? `<span class="db-pct-badge ok">OK</span>` : ''}
        </div>
      </div>`;
    }).join('') : `<div class="empty-state"><strong>Nenhum processo nesta OP</strong>Peça ao planejamento para cadastrar o roteiro.</div>`;

    const pw = meta.projectWork || o.projectWork || '—';
    det.classList.remove('hidden');
    
    const laborOpList = Array.isArray(laborOp) ? laborOp : [];
    const laborOpTotal = laborOpList.reduce((s,r)=>s+(parseFloat(r.hours||r.Hours||0)||0),0);
    const laborOpHtml = laborOpList.map(r=>`<div class="operator-process"><div class="operator-process-info"><strong>${r.workerName||r.name||'-'}</strong><span class="muted">${r.role||r.function||'-'} · ${r.hours||0} h · ${r.workDate?datePt(r.workDate):'-'}</span></div></div>`).join('') || '<div class="muted">Nenhum apontamento de horas.</div>';
det.innerHTML = `
      <div class="panel operator-detail-panel">
        <div class="operator-detail-head">
          <div>
            <h2>${o.orderNumber || 'OP'}</h2>
            <p class="muted">${o.productDescription || o.productCode || ''} · ${o.customerName || ''}</p>
            <p class="muted">Obra: <span class="project-work-badge ${pw==='PRL'?'prl':'prt'}">${pw}</span> · Status: ${badge(o.status)}</p>
          </div>
          <button class="btn" type="button" onclick="closeOperatorDetail()">Fechar</button>
        </div>
        <div class="operator-who muted">Apontando como: <strong>${opName || '—'}</strong></div>
        <h3 style="margin:14px 0 10px;color:var(--muted);font-size:13px">Processos / roteiro</h3>
        <div class="operator-process-list">${processHtml}</div>
        <h3 style="margin:18px 0 10px;color:var(--muted);font-size:13px">Mão de obra · ${laborOpTotal} h</h3>
        <div class="operator-process-list">${laborOpHtml}</div>

        ${!readOnly ? `<div class="toolbar" style="margin-top:14px"><button class="btn primary" onclick="addOrderLabor('${orderId}')">+ Horas</button><button class="btn" onclick="addOrderProcess('${orderId}')">+ Processo</button></div>` : ''}
      </div>`;

    if(scroll) det.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }catch(e){
    toast(e.message || String(e), false);
  }finally{
    setLoading(false);
  }
}

function closeOperatorDetail(){
  _operatorSelectedId = null;
  const det = document.getElementById('operatorDetail');
  if(det){ det.classList.add('hidden'); det.innerHTML = ''; }
  renderOperatorOrderList();
}

async function operatorStartProcess(recordId, orderId){
  if(!assertCanWrite()) return;
  const name = ensureOperatorIdentity();
  if(!name){ toast('Informe o operador/crachá antes de apontar', false); document.getElementById('operatorNameInput')?.focus(); return; }
  try{
    await updateOrderProcess(recordId, orderId, 'started');
    logAudit('operador_iniciar', orderId, name);
    await openOperatorOrder(orderId, false);
  }catch(e){ toast(e.message||String(e), false); }
}

async function operatorCompleteProcess(recordId, orderId){
  if(!assertCanWrite()) return;
  const name = ensureOperatorIdentity();
  if(!name){ toast('Informe o operador/crachá antes de apontar', false); return; }
  const ok = await modalConfirm('Confirmar conclusão deste processo?', 'Concluir processo');
  if(!ok) return;
  try{
    await updateOrderProcess(recordId, orderId, 'completed');
    logAudit('operador_concluir', orderId, name);
    await openOperatorOrder(orderId, false);
  }catch(e){ toast(e.message||String(e), false); }
}

async function operatorApproveProcess(recordId, orderId){
  if(!assertCanWrite()) return;
  const name = ensureOperatorIdentity();
  try{
    await updateOrderProcess(recordId, orderId, 'approved');
    logAudit('operador_aprovar', orderId, name || '—');
    await openOperatorOrder(orderId, false);
  }catch(e){ toast(e.message||String(e), false); }
}





/* ===== RASTREABILIDADE (leve, sem travar a UI) ===== */
let _traceLite = null; // orders, lots, materials, welders, ncrs
const _traceOrderCache = {}; // orderId -> {materials, welders, processes}

async function loadTraceLite(force){
  if(!force && _traceLite && (Date.now()-_traceLite.builtAt) < 120000) return _traceLite;
  const [orders, lots, materials, welders, ncrs] = await Promise.all([
    api('/api/production-orders'),
    api('/api/materials/lots').catch(()=>[]),
    api('/api/materials').catch(()=>[]),
    api('/api/welding/welders').catch(()=>[]),
    api('/api/non-conformances').catch(()=>[])
  ]);
  _traceLite = {
    orders: orders || [],
    lots: lots || [],
    materials: materials || [],
    welders: welders || [],
    ncrs: ncrs || [],
    builtAt: Date.now()
  };
  return _traceLite;
}

async function fetchOrderTrace(orderId){
  if(_traceOrderCache[orderId] && (Date.now()-_traceOrderCache[orderId].at) < 120000){
    return _traceOrderCache[orderId];
  }
  const [materials, welders, processes] = await Promise.all([
    api('/api/custom-records/order-material?parentId='+encodeURIComponent(orderId)).catch(()=>[]),
    api('/api/custom-records/order-welder?parentId='+encodeURIComponent(orderId)).catch(()=>[]),
    api('/api/custom-records/order-process?parentId='+encodeURIComponent(orderId)).catch(()=>[])
  ]);
  _traceOrderCache[orderId] = { materials, welders, processes, at: Date.now() };
  return _traceOrderCache[orderId];
}

function _txt(v){ return String(v??'').toLowerCase(); }

function setTraceResultsHtml(html){
  const host = document.getElementById('traceResults');
  if(host) host.innerHTML = html;
}

async function loadTraceabilityHome(){
  const host = document.getElementById('traceResults');
  const det = document.getElementById('traceDetail');
  if(det){ det.classList.add('hidden'); det.innerHTML=''; }
  setTraceResultsHtml('<div class="list-item">Carregando visão geral…</div>');
  try{
    const idx = await loadTraceLite(true);
    const openNcr = (idx.ncrs||[]).filter(n => {
      const s = String(n.status||n.Status||'');
      return s && s !== 'Closed' && s !== 'Fechada';
    }).length;

    const cards = document.getElementById('traceSummaryCards');
    if(cards){
      cards.innerHTML = `
        <div class="card"><div class="label">Lotes / Heat Numbers</div><div class="value">${(idx.lots||[]).length}</div></div>
        <div class="card"><div class="label">OPs</div><div class="value">${(idx.orders||[]).length}</div></div>
        <div class="card"><div class="label">Soldadores</div><div class="value">${(idx.welders||[]).length}</div></div>
        <div class="card ${openNcr?'hold':''}"><div class="label"></div><div class="value">${openNcr}</div></div>
        <div class="card"><div class="label">Materiais (cadastro)</div><div class="value">${(idx.materials||[]).length}</div></div>`;
    }

    const title = document.getElementById('traceResultsTitle');
    if(title) title.textContent = 'Visão geral — clique em um item para detalhar';

    const lotRows = (idx.lots||[]).slice(0,50).map(l => {
      const heat = String(l.heatNumber||l.HeatNumber||'').replace(/'/g, '');
      return `<div class="list-item clickable-row" onclick="document.getElementById('traceSearch').value='${heat}';runTraceabilitySearch()">
        <strong>Heat ${l.heatNumber||l.HeatNumber||'—'}</strong>
        <span>Lote ${l.lotNumber||l.LotNumber||'—'} · Qtd ${l.remainingQuantity??l.RemainingQuantity??l.quantity??'—'} · ${l.supplierName||l.SupplierName||'Fornecedor —'}</span>
      </div>`;
    }).join('');

    const opRows = (idx.orders||[]).slice(0,40).map(o => `
      <div class="list-item clickable-row" onclick="openTraceOrder('${o.id}')">
        <strong>${o.orderNumber||'OP'} · ${o.productDescription||o.productCode||''}</strong>
        <span>${o.customerName||''} · ${badge(o.status)} · Fim ${datePt(o.dateEnd)}</span>
      </div>`).join('');

    setTraceResultsHtml(`
      <div class="trace-section"><h4>Lotes cadastrados (clique no heat para buscar)</h4>
        ${lotRows || emptyState('Nenhum lote','Cadastre lotes em Materiais ou pela API.')}
      </div>
      <div class="trace-section" style="margin-top:16px"><h4>Ordens de produção</h4>
        ${opRows || emptyState('Nenhuma OP','Crie ordens de produção para rastrear.')}
      </div>
      <p class="muted" style="margin-top:12px;font-size:12px">Dica: a cadeia material → soldador → processo → NCR → Data Book abre ao clicar na OP (carrega só essa OP).</p>`);
  }catch(e){
    setTraceResultsHtml(`<div class="list-item" style="color:var(--danger)">Erro: ${e.message||e}</div>`);
    toast('Erro na rastreabilidade: '+(e.message||e), false);
  }
}

async function runTraceabilitySearch(){
  const q = (document.getElementById('traceSearch')?.value||'').trim();
  if(!q){ await loadTraceabilityHome(); return; }
  setTraceResultsHtml('<div class="list-item">Buscando…</div>');
  document.getElementById('traceDetail')?.classList.add('hidden');
  try{
    const idx = await loadTraceLite(false);
    const qq = _txt(q);

    const lots = (idx.lots||[]).filter(l =>
      _txt(l.heatNumber||l.HeatNumber).includes(qq) ||
      _txt(l.lotNumber||l.LotNumber).includes(qq) ||
      _txt(l.supplierName||l.SupplierName).includes(qq)
    );

    const ordersDirect = (idx.orders||[]).filter(o =>
      _txt(o.orderNumber).includes(qq) ||
      _txt(o.customerName).includes(qq) ||
      _txt(o.productCode).includes(qq) ||
      _txt(o.productDescription).includes(qq)
    );

    const welders = (idx.welders||[]).filter(w =>
      _txt(w.welderName||w.WelderName).includes(qq) ||
      _txt(w.welderId||w.WelderId).includes(qq)
    );

    // Optional: scan materials of orders only if query looks like heat (has digit) and few orders
    const heatLike = /\d/.test(q);
    const heatMatchedOrders = [];
    if(heatLike){
      // Scan all orders in small batches so Heat Number lookup is not limited by order count.
      const list = idx.orders||[];
      for(let i=0;i<list.length;i+=5){
        const batch = list.slice(i,i+5);
        await Promise.all(batch.map(async o => {
          const data = await fetchOrderTrace(o.id);
          const hit = (data.materials||[]).some(m =>
            _txt(m.heatNumber||m.HeatNumber||m.heat).includes(qq) ||
            _txt(m.name||m.description||m.spec).includes(qq)
          );
          if(hit && !ordersDirect.some(x=>x.id===o.id) && !heatMatchedOrders.some(x=>x.id===o.id)){
            heatMatchedOrders.push(o);
          }
        }));
      }
    }

    const allOrders = [...ordersDirect, ...heatMatchedOrders];
    const title = document.getElementById('traceResultsTitle');
    if(title) title.textContent = 'Resultados para: ' + q;

    setTraceResultsHtml(`
      <div class="trace-section">
        <h4>Heat / Lotes (${lots.length})</h4>
        ${lots.length? lots.map(l=>`<div class="list-item"><strong>Heat ${l.heatNumber||l.HeatNumber}</strong><span>Lote ${l.lotNumber||l.LotNumber||'—'} · ${l.supplierName||l.SupplierName||''}</span></div>`).join('') : '<div class="list-item muted">Nenhum lote correspondente</div>'}
      </div>
      <div class="trace-section" style="margin-top:14px">
        <h4>Soldadores (${welders.length})</h4>
        ${welders.length? welders.map(w=>`<div class="list-item"><strong>${w.welderName||w.WelderName}</strong><span>${w.welderId||''} · ${w.process||''}</span></div>`).join('') : '<div class="list-item muted">Nenhum soldador correspondente</div>'}
      </div>
      <div class="trace-section" style="margin-top:14px">
        <h4>OPs relacionadas (${allOrders.length})</h4>
        ${allOrders.length? allOrders.map(o=>`<div class="list-item clickable-row" onclick="openTraceOrder('${o.id}')"><strong>${o.orderNumber}</strong><span>${o.productDescription||o.productCode||''} · ${o.customerName||''}</span></div>`).join('') : '<div class="list-item muted">Nenhuma OP correspondente</div>'}
      </div>`);
  }catch(e){
    setTraceResultsHtml(`<div class="list-item" style="color:var(--danger)">Erro: ${e.message||e}</div>`);
    toast(e.message||String(e), false);
  }
}

async function openTraceOrder(orderId){
  const det = document.getElementById('traceDetail');
  if(!det) return;
  det.classList.remove('hidden');
  det.innerHTML = '<div class="list-item">Carregando cadeia da OP…</div>';
  try{
    const idx = await loadTraceLite(false);
    const o = (idx.orders||[]).find(x => x.id===orderId) || await api('/api/production-orders/'+orderId);
    const data = await fetchOrderTrace(orderId);
    const mats = data.materials || [];
    const linkedW = data.welders || [];
    const processes = data.processes || [];
    const [inspections, dataBooks] = await Promise.all([
      api(`/api/production-orders/${orderId}/inspections`).catch(()=>[]),
      api(`/api/production-orders/${orderId}/databooks`).catch(()=>[])
    ]);
    const ncrs = (idx.ncrs||[]).filter(n => String(n.productionOrderId||n.ProductionOrderId)===String(orderId));
    window._tankFlowTraceExport = { order:o, materials:mats, welders:linkedW, processes, inspections:inspections||[], ncrs, dataBooks:dataBooks||[] };

    let dbFilled=0, dbTotal=0, dbMissing=[];
    let _dbStats=null;
    try{ if(typeof getDataBookStats==='function') _dbStats=await getDataBookStats(orderId); }catch{}
    if(_dbStats){ dbFilled=_dbStats.filled; dbTotal=_dbStats.total; dbMissing=_dbStats.missing; }
    else try{
      const model = await getOrderDataBookModel(orderId);
      const keys = new Set(model.keys||dataBookDocCategories.map(c=>c.key));
      // check categories in parallel batches
      const cats = dataBookDocCategories.filter(c => keys.has(c.key));
      dbTotal = cats.length;
      await Promise.all(cats.map(async c => {
        try{
          const files = await api(`/api/attachments/databook-docs/${orderId}?category=${encodeURIComponent(c.key)}`);
          if(files && files.length) dbFilled++;
          else dbMissing.push(c.label);
        }catch{ dbMissing.push(c.label); }
      }));
    }catch{}
    const dbPct = dbTotal? Math.round(dbFilled*100/dbTotal) : 0;

    const chain = [
      {step:'1. Material / Heat', body: mats.length? mats.map(m=>`<div class="trace-chip"><strong>${m.name||m.Name||m.description||'Material'}</strong><span>Heat: <b>${m.heatNumber||m.HeatNumber||m.heat||'—'}</b> · ${m.spec||m.specification||m.Spec||''} · Qtd ${m.qty||m.quantity||m.Quantity||'—'}</span></div>`).join('') : '<span class="muted">Nenhum material vinculado a esta OP</span>'},
      {step:'2. Soldadores', body: linkedW.length? linkedW.map(w=>`<div class="trace-chip"><strong>${w.welderName||w.name||'Soldador'}</strong><span>${w.welderId||w.code||''} · ${w.process||''}</span></div>`).join('') : '<span class="muted">Nenhum soldador vinculado</span>'},
      {step:'3. Processos / juntas', body: processes.length? processes.map(p=>`<div class="trace-chip"><strong>${p.processName||'Processo'}</strong><span>${p.status||'Pendente'} · ${p.approval||''} · ${formatDateTime(p.startedAt)} → ${formatDateTime(p.endedAt)}</span></div>`).join('') : '<span class="muted">Nenhum processo no roteiro</span>'},
      {step:'4. Inspeções / Qualidade', body: inspections.length? inspections.map(i=>`<div class="trace-chip"><strong>${i.inspectionNumber||i.InspectionNumber||i.inspectionType||i.InspectionType||'Inspeção'} · ${i.result||i.Result||'Pendente'}</strong><span>${i.inspectionType||i.InspectionType||''} · Inspetor: ${i.inspectorId||i.InspectorId||'—'} · ${formatDateTime(i.inspectedAt||i.InspectedAt)}${i.failureDescription||i.FailureDescription?' · Falha: '+(i.failureDescription||i.FailureDescription):''}</span></div>`).join('') : '<span class="muted">Nenhuma inspeção registrada para esta OP</span>'},
      {step:'5. NCR / Não conformidades', body: ncrs.length? ncrs.map(n=>`<div class="trace-chip"><strong>${n.ncrNumber||n.NcrNumber||'NCR'}</strong><span>${n.severity||n.Severity||''} · ${n.status||n.Status||''} · ${n.description||n.Description||''}</span></div>`).join('') : '<span class="muted">Nenhuma NCR vinculada</span>'},
      {step:'6. Data Book', body: `<div class="trace-chip"><strong>Documentação ${dbPct}% · ${dataBooks.length} Data Book(s)</strong><span>${dbFilled}/${dbTotal} pastas com arquivo${dbMissing.length? ' · Faltam: '+dbMissing.slice(0,5).join(', ')+(dbMissing.length>5?'…':''):''}</span>${dataBooks.length?dataBooks.map(d=>`<div class="trace-chip"><strong>${d.orderNumber||d.OrderNumber||'Data Book'} · ${d.status||d.Status||'—'}</strong><span>Gerado em ${formatDateTime(d.generatedAt||d.GeneratedAt)} · ${d.generatedBy||d.GeneratedBy||''}</span></div>`).join(''):'<span class="muted">Nenhum Data Book formal vinculado ainda.</span>'}
        <div class="progress-bar" style="margin-top:8px"><div class="progress-fill ${dbPct>=100?'ok':dbPct>=40?'warn':'bad'}" style="width:${dbPct}%"></div></div>
        <div class="toolbar" style="margin-top:8px">
          <button class="btn sm primary" onclick="downloadDataBookZip('${orderId}')">Baixar ZIP</button>
          <button class="btn sm" onclick="document.querySelector('.nav-btn[data-view=databookdocs]')?.click()">Abrir documentos</button>
        </div></div>`}
    ];

    det.innerHTML = `
      <div class="trace-order-head">
        <div>
          <h3 style="color:var(--text);margin:0 0 6px">${o.orderNumber||'OP'} — ${o.productDescription||o.productCode||''}</h3>
          <p class="muted">${o.customerName||''} · Obra ${o.projectWork||'—'} · Status ${badge(o.status)}</p>
        </div>
        <div class="toolbar"><button class="btn sm" onclick="exportTraceCsv()">Exportar CSV</button><button class="btn sm primary" onclick="exportTracePdf()">Exportar PDF</button><button class="btn" onclick="document.getElementById('traceDetail').classList.add('hidden')">Fechar</button></div>
      </div>
      <div class="trace-chain">
        ${chain.map(c=>`<div class="trace-step"><div class="trace-step-title">${c.step}</div><div class="trace-step-body">${c.body}</div></div>`).join('')}
      </div>`;
    det.scrollIntoView({behavior:'smooth', block:'start'});
  }catch(e){
    det.innerHTML = `<div class="list-item" style="color:var(--danger)">Erro: ${e.message||e}</div>`;
    toast(e.message||String(e), false);
  }
}


// Exportação da rastreabilidade da OP aberta: CSV direto e PDF via impressão do navegador.
function traceExportRows(){
 const t=window._tankFlowTraceExport;if(!t)return null;const rows=[['Tipo','OP','Heat Number','Registro','Detalhes']];const op=t.order||{},opNo=op.orderNumber||op.OrderNumber||'';
 (t.materials||[]).forEach(m=>rows.push(['Material',opNo,m.heatNumber||m.HeatNumber||m.heat||'',m.name||m.Name||m.description||'Material',`Lote: ${m.lotNumber||m.lot||''}; Especificação: ${m.spec||m.specification||''}; Quantidade: ${m.qty||m.quantity||m.Quantity||''}`]));
 (t.welders||[]).forEach(w=>rows.push(['Soldador',opNo,'',w.welderName||w.name||'Soldador',`ID: ${w.welderId||w.code||''}; Processo: ${w.process||''}; Junta: ${w.joint||w.jointNumber||''}`]));
 (t.processes||[]).forEach(p=>rows.push(['Processo',opNo,'',p.processName||'Processo',`Status: ${p.status||''}; Aprovação: ${p.approval||''}; Início: ${p.startedAt||''}; Fim: ${p.endedAt||''}`]));
 (t.inspections||[]).forEach(i=>rows.push(['Inspeção',opNo,'',i.inspectionNumber||i.InspectionNumber||i.inspectionType||i.InspectionType||'',`Tipo: ${i.inspectionType||i.InspectionType||''}; Resultado: ${i.result||i.Result||''}; Inspetor: ${i.inspectorId||i.InspectorId||''}; Data: ${i.inspectedAt||i.InspectedAt||''}; Observação: ${i.notes||i.Notes||i.failureDescription||i.FailureDescription||''}`]));
 (t.ncrs||[]).forEach(n=>rows.push(['NCR',opNo,'',n.ncrNumber||n.NcrNumber||'',`Severidade: ${n.severity||n.Severity||''}; Status: ${n.status||n.Status||''}; Descrição: ${n.description||n.Description||''}`]));
 (t.dataBooks||[]).forEach(d=>rows.push(['Data Book',opNo,'',d.orderNumber||d.OrderNumber||d.id||d.Id||'',`Status: ${d.status||d.Status||''}; Gerado: ${d.generatedAt||d.GeneratedAt||''}; Responsável: ${d.generatedBy||d.GeneratedBy||''}; Certificados: ${(d.materialCertificates||d.MaterialCertificates||[]).join(', ')}; WPS: ${(d.wpsUsed||d.WpsUsed||[]).join(', ')}; Relatórios: ${(d.inspectionReports||d.InspectionReports||[]).join(', ')}`]));
 if(rows.length===1)rows.push(['OP',opNo,'',op.productDescription||op.productCode||'',`Cliente: ${op.customerName||''}; Status: ${op.status||''}`]);return rows;
}
function exportTraceCsv(){const rows=traceExportRows();if(!rows){toast('Abra primeiro uma OP na rastreabilidade.',false);return;}const csv=rows.map(r=>r.map(v=>`"${String(v??'').replace(/"/g,'""')}"`).join(';')).join('\r\n');const blob=new Blob(['\ufeff'+csv],{type:'text/csv;charset=utf-8'});const url=URL.createObjectURL(blob),a=document.createElement('a');a.href=url;a.download=`TankFlow_Rastreio_${(window._tankFlowTraceExport.order?.orderNumber||'OP').replace(/[^a-z0-9_-]/gi,'_')}_${new Date().toISOString().slice(0,10)}.csv`;a.click();setTimeout(()=>URL.revokeObjectURL(url),1000);toast('Relatório CSV exportado.');}
function exportTracePdf(){const t=window._tankFlowTraceExport;if(!t){toast('Abra primeiro uma OP na rastreabilidade.',false);return;}const rows=traceExportRows(),safe=v=>String(v??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));const html=`<!doctype html><html><head><meta charset="utf-8"><title>Rastreabilidade ${safe(t.order?.orderNumber||'OP')}</title><style>body{font-family:Arial,sans-serif;color:#172033;margin:28px}h1{font-size:20px}.meta{background:#f2f5f8;padding:10px}table{border-collapse:collapse;width:100%;font-size:10px}th,td{border:1px solid #aaa;padding:5px;vertical-align:top}@media print{body{margin:14mm}}</style></head><body><h1>TankFlow — Relatório de Rastreabilidade</h1><div class="meta"><b>OP:</b> ${safe(t.order?.orderNumber)}<br><b>Produto:</b> ${safe(t.order?.productDescription||t.order?.productCode)}<br><b>Cliente:</b> ${safe(t.order?.customerName)}<br><b>Status:</b> ${safe(t.order?.status)}<br><b>Emitido:</b> ${new Date().toLocaleString('pt-BR')}</div><h2>Registros rastreáveis</h2><table><thead><tr><th>Tipo</th><th>Heat</th><th>Registro</th><th>Detalhes</th></tr></thead><tbody>${rows.slice(1).map(r=>`<tr><td>${safe(r[0])}</td><td>${safe(r[2])}</td><td>${safe(r[3])}</td><td>${safe(r[4])}</td></tr>`).join('')}</tbody></table><p>Relatório gerado com base nos registros disponíveis no TankFlow.</p><script>window.onload=()=>setTimeout(()=>window.print(),300)</script></body></html>`;const win=window.open('','_blank');if(!win){toast('Pop-up bloqueado. Permita pop-ups para exportar o PDF.',false);return;}win.document.open();win.document.write(html);win.document.close();}


loadDashboard();

// ===== Painel de OPs em andamento/atrasadas como imagem =====
function opBoardStatus(o){
  const state=String(o.status||'').toLowerCase();
  if(['completed','cancelled'].includes(state)) return null;
  const today=new Date(new Date().toDateString());
  const rawStart=o.dateStart||o.customMetadata?.dateStart||o.plannedStartDate||o.actualStartDate;
  const start=rawStart?new Date(String(rawStart).slice(0,10)+'T00:00:00'):null;
  const rawEnd=o.dateEnd||o.customMetadata?.dateEnd||o.plannedEndDate;
  const end=rawEnd?new Date(String(rawEnd).slice(0,10)+'T00:00:00'):null;
  if(start&&!Number.isNaN(start.getTime())&&start>today) return 'Não iniciada';
  if(end&&!Number.isNaN(end.getTime())&&end<today) return 'Atrasada';
  if(state==='onhold') return 'Em hold';
  return 'Em andamento';
}
function opBoardFitText(ctx,text,maxWidth){
  let t=String(text??'—');
  if(ctx.measureText(t).width<=maxWidth) return t;
  while(t.length>1&&ctx.measureText(t+'…').width>maxWidth) t=t.slice(0,-1);
  return t+'…';
}
function opBoardRoundRect(ctx,x,y,w,h,r){
  const rr=Math.min(r,h/2,w/2);
  ctx.beginPath();
  ctx.moveTo(x+rr,y);
  ctx.arcTo(x+w,y,x+w,y+h,rr);
  ctx.arcTo(x+w,y+h,x,y+h,rr);
  ctx.arcTo(x,y+h,x,y,rr);
  ctx.arcTo(x,y,x+w,y,rr);
  ctx.closePath();
}
async function loadOpImageBoard(){
  try{
    const orders=await api('/api/production-orders');
    const rows=orders.map(o=>{
      const status=opBoardStatus(o);
      if(!status) return null;
      return {
        os:o.orderNumber||'—',
        cliente:o.customerName||'—',
        pedido:o.purchaseOrder||o.customMetadata?.purchaseOrder||'N/A',
        descricao:o.productDescription||o.productCode||'—',
        responsavel:o.responsible||o.customMetadata?.responsible||'—',
        inicio:datePt(o.dateStart||o.customMetadata?.dateStart||o.plannedStartDate),
        fim:datePt(o.dateEnd||o.customMetadata?.dateEnd||o.plannedEndDate),
        conclusao:datePt(o.actualEndDate||o.conclusaoReal||'')||'',
        status
      };
    }).filter(Boolean);
    // Ordenar: atrasadas, em andamento, hold, não iniciada
    const orderRank={ 'Atrasada':0,'Em hold':1,'Em andamento':2,'Não iniciada':3 };
    rows.sort((a,b)=>(orderRank[a.status]??9)-(orderRank[b.status]??9)||String(a.os).localeCompare(String(b.os),'pt-BR'));
    renderOpImageBoard(rows);
    const info=document.getElementById('opImageBoardInfo');
    if(info) info.textContent=`Atualizado em ${new Date().toLocaleString('pt-BR')} · ${rows.length} ordem(ns) · 1920×1080`;
  }catch(e){
    toast('Erro ao atualizar painel de OPs: '+e.message,false);
  }
}
function renderOpImageBoard(rows){
  const canvas=document.getElementById('opImageCanvas');
  if(!canvas) return;
  const ctx=canvas.getContext('2d');
  const width=1920, height=1080;
  const headH=110, colH=48, footH=64, padX=28;
  canvas.width=width; canvas.height=height;
  canvas.style.width='100%'; canvas.style.height='auto';

  // fundo
  ctx.fillStyle='#eef3f9';
  ctx.fillRect(0,0,width,height);

  // header gradiente
  const grad=ctx.createLinearGradient(0,0,width,0);
  grad.addColorStop(0,'#0b3a7a');
  grad.addColorStop(0.55,'#0d4ea3');
  grad.addColorStop(1,'#1565c0');
  ctx.fillStyle=grad;
  ctx.fillRect(0,0,width,headH);

  // faixa decorativa
  ctx.fillStyle='rgba(255,255,255,0.08)';
  ctx.fillRect(width-420,0,420,headH);

  // marca
  ctx.fillStyle='#ffffff';
  ctx.font='bold 36px Segoe UI, Arial';
  ctx.fillText('TANKFLOW', padX, 48);
  ctx.font='16px Segoe UI, Arial';
  ctx.fillStyle='#b7d0ef';
  ctx.fillText('MES + QMS', padX, 74);

  // título
  ctx.fillStyle='#ffffff';
  ctx.font='bold 30px Segoe UI, Arial';
  ctx.fillText('PLANEJAMENTO E CONTROLE DE PRODUÇÃO (PCP)', 250, 48);
  ctx.font='18px Segoe UI, Arial';
  ctx.fillStyle='#d4e4f8';
  ctx.fillText('CONTROLE DE ORDENS DE PRODUÇÃO', 250, 78);

  // atualizado
  const upd=`ATUALIZADO EM ${new Date().toLocaleString('pt-BR',{day:'2-digit',month:'2-digit',year:'numeric',hour:'2-digit',minute:'2-digit'})}`;
  ctx.font='15px Segoe UI, Arial';
  ctx.fillStyle='#e3eefc';
  const updW=ctx.measureText(upd).width;
  ctx.fillText(upd, width-padX-updW, 58);

  // colunas (x start, width)
  const cols=[
    {key:'os',label:'Nº DA OP',x:padX,w:140},
    {key:'cliente',label:'CLIENTE',x:180,w:190},
    {key:'pedido',label:'PEDIDO',x:380,w:140},
    {key:'descricao',label:'DESCRIÇÃO DO SERVIÇO',x:530,w:560},
    {key:'responsavel',label:'RESPONSÁVEL',x:1100,w:190},
    {key:'inicio',label:'DATA DE INÍCIO',x:1300,w:150},
    {key:'fim',label:'DATA DE FIM',x:1460,w:150},
    {key:'status',label:'STATUS',x:1630,w:250}
  ];

  // cabeçalho da tabela
  const tableTop=headH+12;
  ctx.fillStyle='#0d47a1';
  opBoardRoundRect(ctx, padX-8, tableTop, width-(padX-8)*2, colH, 10);
  ctx.fill();
  ctx.font='bold 15px Segoe UI, Arial';
  ctx.fillStyle='#ffffff';
  for(const c of cols){
    ctx.fillText(c.label, c.x, tableTop+31);
  }

  const bodyTop=tableTop+colH+4;
  const bodyBottom=height-footH-10;
  const usable=bodyBottom-bodyTop;
  const maxRows=Math.max(rows.length,1);
  const rowH=Math.max(34, Math.min(52, Math.floor(usable/maxRows)));

  const statusStyle={
    'Em andamento':{bg:'#1e88e5',fg:'#fff'},
    'Não iniciada':{bg:'#f9a825',fg:'#1a1a1a'},
    'Atrasada':{bg:'#e53935',fg:'#fff'},
    'Em hold':{bg:'#fb8c00',fg:'#fff'}
  };

  rows.forEach((r,i)=>{
    const y=bodyTop+i*rowH;
    if(y+rowH>bodyBottom) return;
    // zebra
    ctx.fillStyle=i%2===0?'#ffffff':'#e3f0fc';
    ctx.fillRect(padX-8, y, width-(padX-8)*2, rowH);

    // linha inferior sutil
    ctx.strokeStyle='#c5d8ef';
    ctx.beginPath();
    ctx.moveTo(padX-8,y+rowH);
    ctx.lineTo(width-padX+8,y+rowH);
    ctx.stroke();

    const fs=Math.max(13, Math.min(17, Math.floor(rowH*0.42)));
    const textY=y+rowH*0.66;

    for(const c of cols){
      if(c.key==='status'){
        const st=statusStyle[r.status]||{bg:'#607d8b',fg:'#fff'};
        const label=String(r.status||'').toUpperCase();
        ctx.font=`bold ${Math.max(12,fs-1)}px Segoe UI, Arial`;
        const tw=ctx.measureText(label).width;
        const pw=Math.min(c.w-12, tw+22);
        const ph=Math.min(28, rowH-10);
        const px=c.x;
        const py=y+(rowH-ph)/2;
        ctx.fillStyle=st.bg;
        opBoardRoundRect(ctx,px,py,pw,ph,ph/2);
        ctx.fill();
        ctx.fillStyle=st.fg;
        ctx.fillText(label, px+11, py+ph*0.70);
      }else{
        const bold=c.key==='os'||c.key==='cliente';
        ctx.font=`${bold?'bold ':''}${fs}px Segoe UI, Arial`;
        ctx.fillStyle=c.key==='os'?'#0d47a1':'#1b2b3f';
        const val=opBoardFitText(ctx, r[c.key], c.w-8);
        ctx.fillText(val, c.x, textY);
      }
    }
  });

  if(!rows.length){
    ctx.fillStyle='#5a6f88';
    ctx.font='24px Segoe UI, Arial';
    ctx.fillText('Nenhuma ordem ativa para exibir no painel.', padX+20, bodyTop+60);
  }

  // footer
  const fY=height-footH;
  const fgrad=ctx.createLinearGradient(0,fY,width,fY);
  fgrad.addColorStop(0,'#0b3a7a');
  fgrad.addColorStop(1,'#1565c0');
  ctx.fillStyle=fgrad;
  ctx.fillRect(0,fY,width,footH);

  ctx.fillStyle='#ffffff';
  ctx.font='bold 20px Segoe UI, Arial';
  ctx.fillText('TOTAL DE ORDENS DE PRODUÇÃO:', padX, fY+40);

  // pill contador
  const total=String(rows.length);
  ctx.font='bold 20px Segoe UI, Arial';
  const tw=ctx.measureText(total).width;
  const pillW=tw+28, pillH=34;
  const pillX=padX+320, pillY=fY+18;
  ctx.fillStyle='#ffffff';
  opBoardRoundRect(ctx,pillX,pillY,pillW,pillH,pillH/2);
  ctx.fill();
  ctx.fillStyle='#0d47a1';
  ctx.fillText(total, pillX+14, pillY+24);

  ctx.font='16px Segoe UI, Arial';
  ctx.fillStyle='#cfe0f5';
  const right=`Painel TV · 1920×1080 · ${new Date().toLocaleString('pt-BR')}`;
  ctx.fillText(right, width-padX-ctx.measureText(right).width, fY+40);
}

function downloadOpImageBoard(){const canvas=document.getElementById('opImageCanvas');if(!canvas||!canvas.width){toast('Atualize o painel antes de baixar.',false);return;}canvas.toBlob(blob=>{if(!blob){toast('Não foi possível gerar a imagem. Tente atualizar o painel.',false);return;}const url=URL.createObjectURL(blob);const a=document.createElement('a');a.download=`TankFlow_OPs_${new Date().toISOString().slice(0,10)}.png`;a.href=url;a.click();setTimeout(()=>URL.revokeObjectURL(url),1500);},'image/png');}
// Atualização periódica automática do painel
let opBoardRefreshTimer=null;
// ===== Relatórios de calibração de máquinas de solda por TAG =====
async function addCalibrationEquipment(){document.getElementById('modalContent').innerHTML=`<h2>Cadastrar equipamento (TAG)</h2><div class="form-group"><label>TAG do equipamento</label><input id="cal-tag" style="text-transform:uppercase" /></div><div class="form-actions"><button class="btn" onclick="closeModal()">Cancelar</button><button class="btn primary" onclick="submitCalibrationEquipment()">Salvar</button></div>`;document.getElementById('modal').classList.remove('hidden');}
async function submitCalibrationEquipment(){const cleanTag=(document.getElementById('cal-tag')?.value||'').trim().toUpperCase();if(!cleanTag){toast('Informe a TAG',false);return;}try{setLoading(true);const all=await api('/api/custom-records/calibration-equipment'),archived=await getArchivedEquipmentIds('calibration-equipment');if(all.some(e=>!archived.has(String(e.id||e.Id))&&String(e.tag||'').trim().toUpperCase()===cleanTag)){toast('Esta TAG já está cadastrada.',false);return;}await api('/api/custom-records/calibration-equipment',{method:'POST',body:JSON.stringify({id:crypto.randomUUID(),parentId:'',tag:cleanTag,createdAt:new Date().toISOString()})});closeModal();toast('Equipamento cadastrado');loadCalibrationEquipment();logAudit('tag_calibracao',null,cleanTag);}catch(e){toast(e.message,false);}finally{setLoading(false);}}

async function loadCalibrationEquipment(){const host=document.getElementById('calibrationEquipmentList');if(!host)return;try{const all=await api('/api/custom-records/calibration-equipment'),archived=await getArchivedEquipmentIds('calibration-equipment'),equipment=all.filter(e=>!archived.has(String(e.id||e.Id)));host.innerHTML=equipment.map(e=>`<details class="list-item asset-record" id="weld-record-${e.id}"><summary><strong>TAG: ${escapeAssetText(e.tag||'Sem TAG')}</strong><span>Relatórios e certificados de calibração</span></summary><div class="asset-record-body"><div class="date-fields"><label>Data da calibração<input type="date" id="date-cal-calibration-equipment-${e.id}" value="${escapeAssetText(e.calibrationDate||'')}" ${isReadonly()?'readonly':''}></label><label>Validade da calibração<input type="date" id="date-valid-calibration-equipment-${e.id}" value="${escapeAssetText(e.validityDate||'')}" ${isReadonly()?'readonly':''}></label><button class="btn sm primary" onclick="saveAssetDates('calibration-equipment','${e.id}')">Salvar datas</button></div><div class="toolbar"><button class="btn sm" onclick="openEquipmentDetail('calibration-equipment','${e.id}')">Abrir ficha</button><button class="btn sm primary" onclick="uploadCalibrationReport('${e.id}')">+ Anexar relatório/certificado</button><button class="btn sm danger" onclick="deleteCalibrationEquipment('${e.id}')">Arquivar equipamento</button></div><div id="calfiles-${e.id}" class="sublist"></div></div></details>`).join('')||'<div class="list-item">Nenhum equipamento cadastrado.</div>';for(const e of equipment)await renderCalibrationAttachments(e.id,`calfiles-${e.id}`);}catch(e){host.innerHTML='<div class="list-item">Falha ao carregar equipamentos. Verifique a conexão com o servidor e tente atualizar.</div>';toast('Erro ao carregar calibrações: '+e.message,false);}}
function uploadCalibrationReport(recordId){const input=document.createElement('input');input.type='file';input.multiple=true;input.accept='.pdf,.doc,.docx,.jpg,.jpeg,.png';input.onchange=async()=>{if(!input.files?.length)return;try{for(const file of input.files)await uploadFile('calibration-equipment',recordId,'calibration-report',file);toast('Relatório(s) anexado(s)');loadCalibrationEquipment();}catch(e){toast(e.message,false);}};input.click();}
async function renderCalibrationAttachments(recordId,targetId){try{const files=await api(`/api/attachments/calibration-equipment/${recordId}?category=calibration-report`),host=document.getElementById(targetId);if(!host)return;host.innerHTML=files.map(f=>`<div class="list-item"><a class="file-link" href="${f.url}" target="_blank" rel="noopener" onclick="event.preventDefault();previewAttachment('${f.url}','${(f.fileName||'').replace(/\\/g,'\\\\').replace(/'/g,'\\\'')}','${f.contentType||''}')">${f.fileName}</a><span>${f.uploadedAt?new Date(f.uploadedAt).toLocaleString('pt-BR'):''}</span><button class="btn sm danger" onclick="deleteCalibrationAttachment('${f.id}')">Excluir arquivo</button></div>`).join('')||'<small class="muted">Nenhum relatório/certificado anexado.</small>';}catch(e){toast(e.message,false);}}
async function deleteCalibrationAttachment(id){if(!(await modalConfirm('Excluir este relatório/certificado?')))return;try{await api(`/api/attachments/${id}`,{method:'DELETE'});toast('Anexo removido');loadCalibrationEquipment();}catch(e){toast(e.message,false);}}
async function deleteCalibrationEquipment(id){await archiveEquipmentRecord('calibration-equipment',id);}


// ===== Cadastro e documentação de manutenção/calibração de equipamentos =====
/* ===== Categorias de ativos (Manutenção / Calibração) ===== */
window.__assetSelectedCategory = window.__assetSelectedCategory || {};
function assetCategoryType(assetType){return assetType==='machine-maintenance'?'machine-category':'equipment-category';}
function setAssetCategoryUi(assetType, mode, category){
  const breadcrumb=document.getElementById(assetType+'-breadcrumb');
  const catToolbar=document.getElementById(assetType+'-cat-toolbar');
  const itemToolbar=document.getElementById(assetType+'-item-toolbar');
  const titleEl=document.getElementById(assetType+'-category-title');
  if(mode==='items'){
    if(breadcrumb)breadcrumb.classList.remove('hidden');
    if(catToolbar)catToolbar.classList.add('hidden');
    if(itemToolbar)itemToolbar.classList.remove('hidden');
    if(titleEl)titleEl.textContent=category&&category.name?category.name:'Categoria';
  }else{
    if(breadcrumb)breadcrumb.classList.add('hidden');
    if(catToolbar)catToolbar.classList.remove('hidden');
    if(itemToolbar)itemToolbar.classList.add('hidden');
    if(titleEl)titleEl.textContent='';
  }
}
async function loadAssetCategories(assetType){
  const cfg=assetRecordConfig[assetType];if(!cfg)return;
  const host=document.getElementById(cfg.listId);if(!host)return;
  window.__assetSelectedCategory[assetType]=null;
  setAssetCategoryUi(assetType,'categories',null);
  host.innerHTML='<div class="list-item">Carregando categorias…</div>';
  try{
    const catType=assetCategoryType(assetType);
    const [cats, allItems, archived]=await Promise.all([
      api('/api/custom-records/'+catType).catch(()=>[]),
      api('/api/custom-records/'+assetType).catch(()=>[]),
      getArchivedEquipmentIds(assetType)
    ]);
    const activeItems=(allItems||[]).filter(r=>!archived.has(String(r.id||r.Id)));
    const list=Array.isArray(cats)?cats.slice():[];
    list.sort((a,b)=>String(a.name||a.Name||'').localeCompare(String(b.name||b.Name||''),'pt-BR'));
    if(!list.length){
      host.innerHTML=typeof emptyState==='function'
        ? emptyState('Nenhuma categoria','Crie a primeira categoria (ex.: Calandra, Manômetros) e depois cadastre as TAGs dentro dela.')
        : '<div class="list-item">Nenhuma categoria. Use “+ Nova categoria”.</div>';
      return;
    }
    host.innerHTML=list.map(c=>{
      const id=c.id||c.Id;
      const name=c.name||c.Name||'Sem nome';
      const count=activeItems.filter(r=>String(r.categoryId||r.CategoryId||'')===String(id)).length;
      const safeName=String(name).replace(/\\/g,'\\\\').replace(/'/g,"\\'");
      return `<div class="list-item clickable-row asset-category-card" onclick="openAssetCategory('${assetType}','${id}','${safeName}')">
        <div><strong>${escapeAssetText(name)}</strong><span>${count} ${count===1?cfg.title:cfg.plural}</span></div>
        <button class="btn sm danger" type="button" onclick="event.stopPropagation();deleteAssetCategory('${assetType}','${id}','${safeName}')">Excluir</button>
      </div>`;
    }).join('');
  }catch(e){
    host.innerHTML=`<div class="list-item">Falha ao carregar categorias: ${escapeAssetText(e.message||e)}</div>`;
    toast(e.message||'Erro ao carregar categorias',false);
  }
}
function openAssetCategory(assetType, categoryId, categoryName){
  window.__assetSelectedCategory[assetType]={id:categoryId,name:categoryName||''};
  setAssetCategoryUi(assetType,'items',window.__assetSelectedCategory[assetType]);
  loadAssetRecords(assetType);
}
function backToAssetCategories(assetType){
  window.__assetSelectedCategory[assetType]=null;
  loadAssetCategories(assetType);
}
function addAssetCategory(assetType){
  if(typeof isReadonly==='function'&&isReadonly()){toast('Modo leitura: alterações bloqueadas.',false);return;}
  const label=assetType==='machine-maintenance'?'categoria de máquinas':'categoria de equipamentos';
  document.getElementById('modalContent').innerHTML=`<h2>Nova ${label}</h2>
    <div class="form-group"><label>Nome da categoria</label><input id="asset-category-name" placeholder="Ex.: Calandra, Manômetros, Solda..." /></div>
    <div class="form-actions"><button class="btn" type="button" onclick="closeModal()">Cancelar</button>
    <button class="btn primary" type="button" onclick="submitAssetCategory('${assetType}')">Salvar</button></div>`;
  document.getElementById('modal').classList.remove('hidden');
  document.getElementById('asset-category-name')?.focus();
}
async function submitAssetCategory(assetType){
  const name=(document.getElementById('asset-category-name')?.value||'').trim();
  if(!name){toast('Informe o nome da categoria.',false);return;}
  try{
    setLoading(true);
    const catType=assetCategoryType(assetType);
    const existing=await api('/api/custom-records/'+catType).catch(()=>[]);
    if((existing||[]).some(c=>String(c.name||c.Name||'').trim().toLowerCase()===name.toLowerCase())){
      toast('Já existe uma categoria com este nome.',false);return;
    }
    const record={id:crypto.randomUUID(),parentId:assetType,name:name,createdAt:new Date().toISOString()};
    await api('/api/custom-records/'+catType,{method:'POST',body:JSON.stringify(record)});
    closeModal();
    toast('Categoria criada');
    if(typeof logAudit==='function')logAudit('categoria_criada',null,assetType+':'+name);
    await loadAssetCategories(assetType);
  }catch(e){toast(e.message||'Erro ao criar categoria',false);}
  finally{setLoading(false);}
}
async function deleteAssetCategory(assetType, categoryId, categoryName){
  if(typeof isReadonly==='function'&&isReadonly()){toast('Modo leitura: alterações bloqueadas.',false);return;}
  const cfg=assetRecordConfig[assetType];
  const all=await api('/api/custom-records/'+assetType).catch(()=>[]);
  const archived=await getArchivedEquipmentIds(assetType);
  const count=(all||[]).filter(r=>!archived.has(String(r.id||r.Id))&&String(r.categoryId||r.CategoryId||'')===String(categoryId)).length;
  const msg=count>0
    ? `A categoria "${categoryName}" tem ${count} ${count===1?cfg.title:cfg.plural}. Excluir a categoria não apaga os itens, mas eles ficam sem categoria até você reorganizar.`
    : `Excluir a categoria "${categoryName}"?`;
  if(!(await modalConfirm(msg,'Excluir categoria')))return;
  try{
    setLoading(true);
    const catType=assetCategoryType(assetType);
    await api('/api/custom-records/'+catType+'/'+encodeURIComponent(categoryId),{method:'DELETE'});
    toast('Categoria excluída');
    await loadAssetCategories(assetType);
  }catch(e){toast(e.message||'Erro ao excluir categoria',false);}
  finally{setLoading(false);}
}


const assetRecordConfig={
  'machine-maintenance':{listId:'machineMaintenanceList',title:'máquina',plural:'máquinas',description:'Documentos de manutenção',category:'maintenance-document',fileLabel:'documento(s) de manutenção',empty:'Nenhum documento de manutenção anexado.'},
  'equipment-calibration':{listId:'equipmentCalibrationList',title:'equipamento',plural:'equipamentos',description:'Certificados e relatórios de calibração',category:'equipment-calibration-certificate',fileLabel:'certificado(s)/relatório(s) de calibração',empty:'Nenhum certificado ou relatório anexado.'}
};
function escapeAssetText(value){return String(value??'').replace(/[&<>"']/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[c]));}
async function addAssetRecord(type){const cfg=assetRecordConfig[type];if(!cfg)return;const selectedCat=(window.__assetSelectedCategory&&window.__assetSelectedCategory[type])||null;if(!selectedCat||!selectedCat.id){toast('Abra uma categoria antes de cadastrar.',false);return;}document.getElementById('modalContent').innerHTML=`<h2>Cadastrar ${cfg.title}</h2><p class="muted">Categoria: <strong>${escapeAssetText(selectedCat.name||'')}</strong></p><div class="form-group"><label>TAG</label><input id="asset-tag" style="text-transform:uppercase" /></div><div class="form-actions"><button class="btn" onclick="closeModal()">Cancelar</button><button class="btn primary" onclick="submitAssetRecord('${type}')">Salvar</button></div>`;document.getElementById('modal').classList.remove('hidden');}
async function submitAssetRecord(type){const cfg=assetRecordConfig[type];if(!cfg)return;const cleanTag=(document.getElementById('asset-tag')?.value||'').trim().toUpperCase();if(!cleanTag){toast('Informe uma TAG válida.',false);return;}try{setLoading(true);const existing=await api(`/api/custom-records/${type}`),archived=await getArchivedEquipmentIds(type);if(existing.some(e=>!archived.has(String(e.id||e.Id))&&String(e.tag||'').trim().toUpperCase()===cleanTag)){toast('Esta TAG já está cadastrada nesta aba.',false);return;}const selectedCat=(window.__assetSelectedCategory&&window.__assetSelectedCategory[type])||null;const record={id:crypto.randomUUID(),parentId:type,tag:cleanTag,categoryId:selectedCat&&selectedCat.id||'',categoryName:selectedCat&&selectedCat.name||'',createdAt:new Date().toISOString()};await api(`/api/custom-records/${type}`,{method:'POST',body:JSON.stringify(record)});closeModal();await loadAssetRecords(type);await loadValidityAlerts();toast(`${cfg.title[0].toUpperCase()+cfg.title.slice(1)} cadastrada.`);logAudit('tag_cadastrada',null,`${type}:${cleanTag}`);}catch(e){toast(e.message||String(e),false);}finally{setLoading(false);}}

async function loadAssetRecords(type){const cfg=assetRecordConfig[type];if(!cfg)return;const host=document.getElementById(cfg.listId);if(!host)return;try{const all=await api(`/api/custom-records/${type}`),archived=await getArchivedEquipmentIds(type);let records=all.filter(r=>!archived.has(String(r.id||r.Id)));const selectedCat=(window.__assetSelectedCategory&&window.__assetSelectedCategory[type])||null;if(selectedCat&&selectedCat.id){records=records.filter(r=>String(r.categoryId||r.CategoryId||'')===String(selectedCat.id));}host.innerHTML=records.map(r=>`<details class="list-item asset-record" id="asset-record-${r.id}"><summary><strong>TAG: ${escapeAssetText(r.tag||'Sem TAG')}</strong><span>${cfg.description}</span></summary><div class="asset-record-body"><div class="date-fields"><label>${type==='machine-maintenance'?'Data da manutenção':'Data da calibração'}<input type="date" id="date-cal-${type}-${r.id}" value="${escapeAssetText(r.calibrationDate||'')}" ${isReadonly()?'readonly':''}></label><label>Data de validade<input type="date" id="date-valid-${type}-${r.id}" value="${escapeAssetText(r.validityDate||'')}" ${isReadonly()?'readonly':''}></label><button class="btn sm primary" onclick="saveAssetDates('${type}','${r.id}')">Salvar datas</button></div><div class="toolbar"><button class="btn sm" onclick="openEquipmentDetail('${type}','${r.id}')">Abrir ficha</button><button class="btn sm primary" onclick="uploadAssetDocument('${type}','${r.id}')">+ Anexar ${cfg.fileLabel}</button><button class="btn sm danger" onclick="deleteAssetRecord('${type}','${r.id}')">Arquivar ${cfg.title}</button></div><div id="asset-files-${type}-${r.id}" class="sublist">Carregando documentos...</div></div></details>`).join('')||`<div class="list-item">Nenhuma ${cfg.title} cadastrada.</div>`;for(const r of records)await renderAssetDocuments(type,r.id,`asset-files-${type}-${r.id}`);}catch(e){host.innerHTML='<div class="list-item">Falha ao carregar os registros. Verifique a conexão com o servidor e tente atualizar.</div>';toast(`Erro ao carregar ${cfg.plural}: ${e.message}`,false);}}
async function saveAssetDates(type,recordId){try{const records=await api(`/api/custom-records/${type}`),record=records.find(r=>r.id===recordId);if(!record)throw new Error('Cadastro não encontrado. Atualize a lista.');const calibrationDate=document.getElementById(`date-cal-${type}-${recordId}`)?.value||'',validityDate=document.getElementById(`date-valid-${type}-${recordId}`)?.value||'',changed=calibrationDate!==String(record.calibrationDate||'')||validityDate!==String(record.validityDate||'');await api(`/api/custom-records/${type}`,{method:'POST',body:JSON.stringify({...record,calibrationDate,validityDate,updatedAt:new Date().toISOString()})});if(changed&&(calibrationDate||validityDate)){try{await api('/api/custom-records/equipment-calibration-history',{method:'POST',body:JSON.stringify({id:crypto.randomUUID(),parentId:recordId,equipmentId:recordId,equipmentType:type,tag:record.tag||'',calibrationDate,validityDate,previousCalibrationDate:record.calibrationDate||'',previousValidityDate:record.validityDate||'',updatedAt:new Date().toISOString(),event:'Datas de calibração/manutenção atualizadas'})});}catch(historyError){toast('Datas salvas, mas não foi possível registrar o histórico: '+historyError.message,false);}}toast('Datas salvas. Os alertas do painel foram atualizados.');if(type==='calibration-equipment')await loadCalibrationEquipment();else await loadAssetRecords(type);await loadValidityAlerts();}catch(e){toast('Não foi possível salvar as datas: '+e.message,false);}}
function uploadAssetDocument(type,recordId){const cfg=assetRecordConfig[type];if(!cfg)return;const input=document.createElement('input');input.type='file';input.multiple=true;input.accept='.pdf,.doc,.docx,.xls,.xlsx,.jpg,.jpeg,.png';input.onchange=async()=>{if(!input.files?.length)return;try{for(const file of input.files)await uploadFile(type,recordId,cfg.category,file);toast('Documento(s) anexado(s) com sucesso.');await loadAssetRecords(type);}catch(e){toast(`Falha ao anexar documento: ${e.message}`,false);}};input.click();}
async function renderAssetDocuments(type,recordId,targetId){const cfg=assetRecordConfig[type];try{const files=await api(`/api/attachments/${type}/${recordId}?category=${encodeURIComponent(cfg.category)}`),host=document.getElementById(targetId);if(!host)return;host.innerHTML=files.map(f=>`<div class="list-item asset-file"><a class="file-link" href="${escapeAssetText(f.url)}" target="_blank" rel="noopener" onclick="event.preventDefault();previewAttachment('${f.url}','${(f.fileName||'').replace(/'/g,'\\\'')}','${f.contentType||''}')">${escapeAssetText(f.fileName)}</a><span>${f.uploadedAt?new Date(f.uploadedAt).toLocaleString('pt-BR'):''}</span><button class="btn sm danger" onclick="deleteAssetDocument('${type}','${recordId}','${f.id}')">Excluir arquivo</button></div>`).join('')||`<small class="muted">${cfg.empty}</small>`;}catch(e){const host=document.getElementById(targetId);if(host)host.innerHTML='<small class="muted">Não foi possível carregar os documentos.</small>';toast(e.message,false);}}
async function deleteAssetDocument(type,recordId,fileId){if(!(await modalConfirm('Excluir este documento permanentemente?')))return;try{await api(`/api/attachments/${fileId}`,{method:'DELETE'});toast('Documento excluído.');await renderAssetDocuments(type,recordId,`asset-files-${type}-${recordId}`);}catch(e){toast(e.message,false);}}
async function deleteAssetRecord(type,recordId){await archiveEquipmentRecord(type,recordId);}

// ===== Equipamentos: arquivo lógico, fichas individuais e acompanhamento externo =====
const equipmentModuleNames={
 'calibration-equipment':'Calibração de máquina de solda',
 'machine-maintenance':'Manutenção de máquina',
 'equipment-calibration':'Calibração de equipamento'
};
async function getArchivedEquipmentIds(type){const entries=await api('/api/custom-records/equipment-archive');return new Set(entries.filter(a=>a.originalType===type).map(a=>String(a.originalId||a.parentId)));}
async function archiveEquipmentRecord(type,id){if(!assertCanWrite())return;const records=await api(`/api/custom-records/${type}`),record=records.find(r=>String(r.id||r.Id)===String(id));if(!record){toast('Equipamento não encontrado.',false);return;}const reason=await modalPrompt('Informe obrigatoriamente o motivo do arquivamento/exclusão:');if(reason===null)return;if(!String(reason).trim()){toast('O motivo da exclusão é obrigatório.',false);return;}try{const archives=await api('/api/custom-records/equipment-archive');if(archives.some(a=>String(a.originalId)===String(id)&&a.originalType===type)){toast('Este equipamento já está arquivado.',false);return;}const session=getSession()||{};await api('/api/custom-records/equipment-archive',{method:'POST',body:JSON.stringify({id:crypto.randomUUID(),parentId:type,originalId:String(id),originalType:type,tag:record.tag||'',reason:String(reason).trim(),deletedAt:new Date().toISOString(),deletedBy:session.user||'Administrador',snapshot:record})});toast('Equipamento arquivado. Documentos e histórico preservados.');if(type==='calibration-equipment')await loadCalibrationEquipment();else await loadAssetRecords(type);await loadValidityAlerts();await loadExternalEquipmentDashboard();}catch(e){toast('Falha ao arquivar equipamento: '+e.message,false);}}
async function loadEquipmentArchive(){const host=document.getElementById('equipmentArchiveList');if(!host)return;try{const archive=await api('/api/custom-records/equipment-archive');host.innerHTML=archive.sort((a,b)=>String(b.deletedAt||'').localeCompare(String(a.deletedAt||''))).map(a=>`<div class="list-item archived-equipment"><div><strong>${escapeAssetText(a.tag||a.snapshot?.tag||'Sem TAG')} · ${escapeAssetText(equipmentModuleNames[a.originalType]||a.originalType||'Equipamento')}</strong><span>Excluído em ${datePt(String(a.deletedAt||'').slice(0,10))} por ${escapeAssetText(a.deletedBy||'—')}<br><strong>Motivo:</strong> ${escapeAssetText(a.reason||'Não informado')}</span></div>${!isReadonly()?`<div style="display:flex;gap:8px;flex-wrap:wrap"><button class="btn sm success" onclick="restoreArchivedEquipment('${a.id}')">Restaurar</button><button class="btn sm danger" onclick="purgeArchivedEquipment('${a.id}')">Excluir definitivo</button></div>`:''}</div>`).join('')||emptyState('Nenhum equipamento arquivado','Equipamentos excluídos aparecerão aqui com seus motivos.');}catch(e){host.innerHTML=emptyState('Não foi possível carregar o arquivo',escapeAssetText(e.message||''));}}
async function purgeArchivedEquipment(archiveId){
  if(!assertCanWrite())return;
  const archive=await api('/api/custom-records/equipment-archive');
  const entry=archive.find(a=>String(a.id)===String(archiveId));
  if(!entry){toast('Registro arquivado não encontrado.',false);return;}
  const tag=entry.tag||entry.snapshot?.tag||'Sem TAG';
  const type=entry.originalType||'';
  const originalId=String(entry.originalId||'');
  if(!(await modalConfirm(`Excluir DEFINITIVAMENTE "${tag}"?\n\nIsso remove o arquivamento, o cadastro original e os anexos vinculados. Esta ação não pode ser desfeita.`,'Excluir definitivo')))return;
  try{
    setLoading(true);
    // remove anexos do equipamento original
    if(originalId&&type){
      try{
        const files=await api(`/api/attachments/${encodeURIComponent(type)}/${encodeURIComponent(originalId)}`);
        for(const f of (files||[])){
          const fid=f.id||f.Id;
          if(fid) await api(`/api/attachments/${fid}`,{method:'DELETE'});
        }
      }catch(_){ /* anexos podem já não existir */ }
      try{
        await api(`/api/custom-records/${encodeURIComponent(type)}/${encodeURIComponent(originalId)}`,{method:'DELETE'});
      }catch(_){ /* registro original pode já ter sido removido */ }
    }
    await api(`/api/custom-records/equipment-archive/${encodeURIComponent(archiveId)}`,{method:'DELETE'});
    toast('Equipamento excluído definitivamente.');
    if(typeof logAudit==='function') logAudit('equipamento_purge',null,`${type}:${tag}`);
    await loadEquipmentArchive();
    await loadValidityAlerts();
  }catch(e){
    toast('Falha ao excluir definitivamente: '+(e.message||e),false);
  }finally{
    setLoading(false);
  }
}
async function restoreArchivedEquipment(archiveId){if(!assertCanWrite())return;if(!(await modalConfirm('Restaurar este equipamento? Ele voltará à sua aba original e os documentos continuarão vinculados.')))return;try{const archive=await api('/api/custom-records/equipment-archive'),entry=archive.find(a=>String(a.id)===String(archiveId));if(!entry)throw new Error('Registro arquivado não encontrado.');await api(`/api/custom-records/equipment-archive/${archiveId}`,{method:'DELETE'});toast('Equipamento restaurado.');loadEquipmentArchive();if(entry.originalType==='calibration-equipment')loadCalibrationEquipment();else loadAssetRecords(entry.originalType);loadValidityAlerts();loadExternalEquipmentDashboard();}catch(e){toast('Falha ao restaurar: '+e.message,false);}}
function equipmentConfig(type){if(type==='calibration-equipment')return {title:'Máquina de solda',category:'calibration-report',dateLabel:'Calibração'};return assetRecordConfig[type]||{title:'Equipamento',category:'',dateLabel:'Calibração'};}
async function openEquipmentDetail(type,id,tab='summary'){try{const rows=await api(`/api/custom-records/${type}`),record=rows.find(r=>String(r.id||r.Id)===String(id));if(!record)throw new Error('Equipamento não encontrado.');const cfg=equipmentConfig(type);const host=document.getElementById('modalContent');host.innerHTML=`<div class="equipment-detail"><header class="equipment-detail-head"><div><h2>Ficha do equipamento</h2><p class="muted">${escapeAssetText(equipmentModuleNames[type]||cfg.title)} · TAG ${escapeAssetText(record.tag||'—')}</p></div><button class="btn" onclick="closeModal()">Fechar</button></header><nav class="equipment-detail-tabs"><button class="btn sm ${tab==='summary'?'primary':''}" onclick="openEquipmentDetail('${type}','${id}','summary')">Resumo</button><button class="btn sm ${tab==='documents'?'primary':''}" onclick="openEquipmentDetail('${type}','${id}','documents')">Documentos</button><button class="btn sm ${tab==='tracking'?'primary':''}" onclick="openEquipmentDetail('${type}','${id}','tracking')">Acompanhamento</button><button class="btn sm ${tab==='history'?'primary':''}" onclick="openEquipmentDetail('${type}','${id}','history')">Histórico</button></nav><div id="equipmentDetailTabContent"></div></div>`;document.getElementById('modal').classList.remove('hidden');const body=document.getElementById('equipmentDetailTabContent');if(tab==='summary'){body.innerHTML=`<div class="equipment-detail-grid"><div class="panel"><h3>Identificação</h3><p><strong>TAG:</strong> ${escapeAssetText(record.tag||'—')}</p><p><strong>Tipo:</strong> ${escapeAssetText(equipmentModuleNames[type]||cfg.title)}</p><p><strong>Data:</strong> ${datePt(record.calibrationDate||record.maintenanceDate)}</p><p><strong>Validade:</strong> ${datePt(record.validityDate)}</p></div><div class="panel"><h3>Observações</h3><textarea id="equipmentDetailNotes" rows="5" placeholder="Observações sobre este equipamento..." ${isReadonly()?'readonly':''}>${escapeAssetText(record.notes||'')}</textarea>${!isReadonly()?`<button class="btn sm primary" onclick="saveEquipmentNotes('${type}','${id}')">Salvar observações</button>`:''}</div></div>`;}else if(tab==='documents'){const files=await api(`/api/attachments/${type}/${id}`);body.innerHTML=`<div class="panel"><div class="toolbar">${!isReadonly()?`<button class="btn primary" onclick="${type==='calibration-equipment'?`uploadCalibrationReport('${id}')`:`uploadAssetDocument('${type}','${id}')`}">+ Anexar documento</button>`:''}</div><div class="list">${files.map(f=>`<div class="list-item"><a class="file-link" href="${escapeAssetText(f.url)}" onclick="event.preventDefault();previewAttachment('${f.url}','${escapeAssetText(f.fileName||'')}','${escapeAssetText(f.contentType||'')}')">${escapeAssetText(f.fileName||'Arquivo')}</a><span>${datePt(String(f.uploadedAt||'').slice(0,10))}</span></div>`).join('')||'<small class="muted">Nenhum documento anexado.</small>'}</div></div>`;}else if(tab==='tracking'){const tracking=await getEquipmentTracking(type,id);body.innerHTML=`<div class="panel"><div class="toolbar">${!isReadonly()?`<button class="btn primary" onclick="addEquipmentExternalTracking('${type}','${id}')">Registrar envio para manutenção/calibração</button>`:''}</div><div class="list">${renderEquipmentTrackingRows(tracking,type,id)||emptyState('Nenhum acompanhamento','Registre quando o equipamento for enviado para serviço externo.')}</div></div>`;}else if(tab==='history'){const [tracking,calHistory]=await Promise.all([getEquipmentTracking(type,id),api('/api/custom-records/equipment-calibration-history')]);const history=calHistory.filter(h=>h.equipmentType===type&&String(h.equipmentId)===String(id)).sort((a,b)=>String(b.updatedAt||'').localeCompare(String(a.updatedAt||'')));body.innerHTML=`<div class="panel"><h3>Histórico do equipamento</h3><div class="list"><div class="list-item"><strong>Cadastro</strong><span>${datePt(String(record.createdAt||'').slice(0,10))}</span></div>${record.calibrationDate?`<div class="list-item"><strong>Datas atuais · ${escapeAssetText(cfg.dateLabel||'Calibração')}</strong><span>${datePt(record.calibrationDate)} · Validade: ${datePt(record.validityDate)}</span></div>`:''}${history.map(h=>`<div class="list-item"><strong>${escapeAssetText(h.event||'Datas atualizadas')}</strong><span>Atualizado em: ${datePt(String(h.updatedAt||'').slice(0,10))}<br>Data: ${datePt(h.calibrationDate)} · Validade: ${datePt(h.validityDate)}</span><small>Anterior: ${datePt(h.previousCalibrationDate)} · Validade anterior: ${datePt(h.previousValidityDate)}</small></div>`).join('')}${tracking.map(t=>`<div class="list-item"><strong>${escapeAssetText(t.serviceType||'Serviço externo')} · ${escapeAssetText(externalStatusLabel(t.status))}</strong><span>Enviado: ${datePt(t.dateSent)} · Previsão: ${datePt(t.expectedReturn)} · Retorno: ${datePt(t.returnedAt)}</span><small>${escapeAssetText(t.company||'')} · ${escapeAssetText(t.notes||'')}</small></div>`).join('')}</div></div>`;}}catch(e){toast('Não foi possível abrir a ficha: '+e.message,false);}}
async function saveEquipmentNotes(type,id){try{const rows=await api(`/api/custom-records/${type}`),record=rows.find(r=>String(r.id||r.Id)===String(id));if(!record)throw new Error('Equipamento não encontrado.');record.notes=document.getElementById('equipmentDetailNotes')?.value||'';record.updatedAt=new Date().toISOString();await api(`/api/custom-records/${type}`,{method:'POST',body:JSON.stringify(record)});toast('Observações salvas.');openEquipmentDetail(type,id,'summary');}catch(e){toast('Falha ao salvar observações: '+e.message,false);}}
async function getEquipmentTracking(type,id){const all=await api('/api/custom-records/equipment-outgoing');return all.filter(t=>t.equipmentType===type&&String(t.equipmentId)===String(id));}
function externalStatusLabel(status){return ({Sent:'Enviado',InService:'Em manutenção/calibração',AwaitingQuote:'Aguardando orçamento',Completed:'Serviço concluído',Returned:'Retornado'})[status]||status||'Enviado';}
function externalStatusClass(status){return status==='Returned'?'success':status==='Completed'?'success':status==='AwaitingQuote'?'warning':status==='InService'?'info':'warning';}
function renderEquipmentTrackingRows(tracking,type,id){return tracking.slice().sort((a,b)=>String(b.dateSent||'').localeCompare(String(a.dateSent||''))).map(t=>`<div class="list-item external-tracking-row"><div><strong>${escapeAssetText(t.company||'Empresa externa')} · ${escapeAssetText(t.serviceType||'Serviço')}</strong><span>Enviado: ${datePt(t.dateSent)} · Previsão: ${datePt(t.expectedReturn)} · ${escapeAssetText(t.responsible||'')}</span><small>${escapeAssetText(t.notes||'')}</small><span class="badge ${externalStatusClass(t.status)}">${escapeAssetText(externalStatusLabel(t.status))}</span></div>${!isReadonly()?`<div class="tracking-actions"><button class="btn sm" onclick="editEquipmentExternalTracking('${t.id}','${type}','${id}')">Editar</button>${t.status!=='Returned'?`<button class="btn sm" onclick="updateEquipmentTrackingStatus('${t.id}','AwaitingQuote','${type}','${id}')">Aguardando orçamento</button><button class="btn sm" onclick="updateEquipmentTrackingStatus('${t.id}','InService','${type}','${id}')">Em serviço</button><button class="btn sm" onclick="updateEquipmentTrackingStatus('${t.id}','Completed','${type}','${id}')">Concluído</button><button class="btn sm success" onclick="updateEquipmentTrackingStatus('${t.id}','Returned','${type}','${id}')">Registrar retorno</button>`:''}</div>`:''}</div>`).join('');}
function addEquipmentExternalTracking(type,id){if(!assertCanWrite())return;const recordType=type==='machine-maintenance'?'Manutenção':type==='calibration-equipment'?'Calibração de máquina de solda':'Calibração de equipamento';document.getElementById('modalContent').innerHTML=`<h2>Registrar envio externo</h2><div class="form-group"><label>Tipo de serviço</label><select id="out-service"><option>${recordType}</option><option>Manutenção</option><option>Calibração</option><option>Reparo</option></select></div><div class="form-group"><label>Empresa / responsável externo</label><input id="out-company" required placeholder="Empresa prestadora"/></div><div class="form-group"><label>Data de envio</label><input id="out-sent" type="date" value="${localDateKey()}" required/></div><div class="form-group"><label>Previsão de retorno</label><input id="out-return" type="date" required/></div><div class="form-group"><label>Responsável pelo envio</label><input id="out-responsible" placeholder="Nome"/></div><div class="form-group"><label>Status</label><select id="out-status"><option value="Sent">Enviado</option><option value="InService">Em manutenção/calibração</option><option value="AwaitingQuote">Aguardando orçamento</option><option value="Completed">Serviço concluído</option></select></div><div class="form-group"><label>Observações</label><textarea id="out-notes" rows="3"></textarea></div><div class="form-actions"><button class="btn" onclick="closeModal()">Cancelar</button><button class="btn primary" onclick="saveEquipmentExternalTracking('${type}','${id}')">Salvar envio</button></div>`;document.getElementById('modal').classList.remove('hidden');}
async function saveEquipmentExternalTracking(type,id){const company=document.getElementById('out-company')?.value.trim()||'',dateSent=document.getElementById('out-sent')?.value||'',expectedReturn=document.getElementById('out-return')?.value||'';if(!company||!dateSent||!expectedReturn){toast('Empresa, data de envio e previsão de retorno são obrigatórias.',false);return;}if(expectedReturn<dateSent){toast('A previsão de retorno não pode ser anterior ao envio.',false);return;}try{const records=await api(`/api/custom-records/${type}`),equipment=records.find(r=>String(r.id||r.Id)===String(id));if(!equipment)throw new Error('Equipamento não encontrado.');await api('/api/custom-records/equipment-outgoing',{method:'POST',body:JSON.stringify({id:crypto.randomUUID(),parentId:id,equipmentId:id,equipmentType:type,equipmentTag:equipment.tag||'',serviceType:document.getElementById('out-service')?.value||'Serviço',company,dateSent,expectedReturn,responsible:document.getElementById('out-responsible')?.value||'',notes:document.getElementById('out-notes')?.value||'',status:document.getElementById('out-status')?.value||'Sent',createdAt:new Date().toISOString()})});toast('Acompanhamento registrado.');closeModal();openEquipmentDetail(type,id,'tracking');loadExternalEquipmentDashboard();}catch(e){toast('Falha ao registrar acompanhamento: '+e.message,false);}}
async function editEquipmentExternalTracking(trackId,type,id){try{const rows=await api('/api/custom-records/equipment-outgoing'),t=rows.find(x=>String(x.id||x.Id)===String(trackId));if(!t)throw new Error('Acompanhamento não encontrado.');document.getElementById('modalContent').innerHTML=`<h2>Editar acompanhamento externo</h2><div class="form-group"><label>Tipo de serviço</label><input id="edit-out-service" value="${escapeAssetText(t.serviceType||'')}" /></div><div class="form-group"><label>Empresa / responsável externo</label><input id="edit-out-company" value="${escapeAssetText(t.company||'')}" /></div><div class="form-group"><label>Data de envio</label><input id="edit-out-sent" type="date" value="${escapeAssetText(t.dateSent||'')}" /></div><div class="form-group"><label>Previsão de retorno</label><input id="edit-out-return" type="date" value="${escapeAssetText(t.expectedReturn||'')}" /></div><div class="form-group"><label>Responsável pelo envio</label><input id="edit-out-responsible" value="${escapeAssetText(t.responsible||'')}" /></div><div class="form-group"><label>Status</label><select id="edit-out-status"><option value="Sent">Enviado</option><option value="InService">Em manutenção/calibração</option><option value="AwaitingQuote">Aguardando orçamento</option><option value="Completed">Serviço concluído</option><option value="Returned">Retornado</option></select></div><div class="form-group"><label>Observações</label><textarea id="edit-out-notes" rows="3">${escapeAssetText(t.notes||'')}</textarea></div><div class="form-actions"><button class="btn" onclick="closeModal()">Cancelar</button><button class="btn primary" onclick="saveEquipmentExternalTrackingEdit('${trackId}','${type}','${id}')">Salvar alterações</button></div>`;document.getElementById('modal').classList.remove('hidden');document.getElementById('edit-out-status').value=t.status||'Sent';}catch(e){toast('Não foi possível abrir a edição: '+e.message,false);}}
async function saveEquipmentExternalTrackingEdit(trackId,type,id){const company=document.getElementById('edit-out-company')?.value.trim()||'',dateSent=document.getElementById('edit-out-sent')?.value||'',expectedReturn=document.getElementById('edit-out-return')?.value||'';if(!company||!dateSent||!expectedReturn){toast('Empresa, envio e previsão de retorno são obrigatórios.',false);return;}if(expectedReturn<dateSent){toast('Previsão de retorno não pode ser anterior ao envio.',false);return;}try{const rows=await api('/api/custom-records/equipment-outgoing'),t=rows.find(x=>String(x.id||x.Id)===String(trackId));if(!t)throw new Error('Acompanhamento não encontrado.');const status=document.getElementById('edit-out-status')?.value||'Sent';const updated={...t,serviceType:document.getElementById('edit-out-service')?.value||'',company,dateSent,expectedReturn,responsible:document.getElementById('edit-out-responsible')?.value||'',notes:document.getElementById('edit-out-notes')?.value||'',status,updatedAt:new Date().toISOString()};if(status==='Returned'&&!updated.returnedAt)updated.returnedAt=localDateKey();if(status==='Completed'&&!updated.completedAt)updated.completedAt=localDateKey();await api('/api/custom-records/equipment-outgoing',{method:'POST',body:JSON.stringify(updated)});closeModal();toast('Acompanhamento atualizado.');openEquipmentDetail(type,id,'tracking');loadExternalEquipmentDashboard();}catch(e){toast('Falha ao salvar acompanhamento: '+e.message,false);}}
async function updateEquipmentTrackingStatus(trackId,status,type,id){if(!assertCanWrite())return;if(status==='Returned'&&!(await modalConfirm('Confirmar que este equipamento retornou à empresa?')))return;try{const rows=await api('/api/custom-records/equipment-outgoing'),track=rows.find(t=>String(t.id||t.Id)===String(trackId));if(!track)throw new Error('Acompanhamento não encontrado.');track.status=status;if(status==='Returned')track.returnedAt=localDateKey();track.updatedAt=new Date().toISOString();await api('/api/custom-records/equipment-outgoing',{method:'POST',body:JSON.stringify(track)});toast(status==='Returned'?'Retorno registrado.':'Status atualizado.');openEquipmentDetail(type,id,'tracking');loadExternalEquipmentDashboard();}catch(e){toast('Falha ao atualizar acompanhamento: '+e.message,false);}}
async function loadExternalEquipmentDashboard(){const host=document.getElementById('dashExternalEquipment'),countEl=document.getElementById('externalEquipmentCount');if(!host)return;try{const tracking=await api('/api/custom-records/equipment-outgoing'),today=localDateKey();const open=tracking.filter(t=>t.status!=='Returned'),late=open.filter(t=>t.expectedReturn&&t.expectedReturn<today),serviceCompleted=tracking.filter(t=>t.status==='Completed'),returned=tracking.filter(t=>t.status==='Returned');if(countEl){countEl.textContent=String(open.length);countEl.classList.toggle('hidden',open.length===0);}host.innerHTML=`<div class="external-equipment-summary"><span><strong>${open.length}</strong> em aberto</span><span class="warning"><strong>${late.length}</strong> atrasado(s)</span><span><strong>${serviceCompleted.length}</strong> serviço(s) concluído(s)</span><span class="success"><strong>${returned.length}</strong> retornado(s)</span></div>`+(open.length?open.slice().sort((a,b)=>String(a.expectedReturn||'').localeCompare(String(b.expectedReturn||''))).map(t=>`<div class="list-item"><div><strong>${escapeAssetText(t.equipmentTag||'TAG —')} · ${escapeAssetText(equipmentModuleNames[t.equipmentType]||t.equipmentType||'Equipamento')}</strong><span>${escapeAssetText(t.company||'')} · ${externalStatusLabel(t.status)} · Previsto: ${datePt(t.expectedReturn)}</span><small>${t.expectedReturn&&t.expectedReturn<today?`<strong class="late-text">Atrasado há ${daysBetweenDateKeys(t.expectedReturn,today)} dia(s)</strong>`:`Enviado: ${datePt(t.dateSent)}`}</small></div><button class="btn sm" onclick="openEquipmentDetail('${t.equipmentType}','${t.equipmentId}','tracking')">Abrir ficha</button></div>`).join(''):`<div class="list-item">Nenhum equipamento está atualmente fora da empresa.</div>`);}catch(e){host.innerHTML=emptyState('Não foi possível carregar acompanhamentos',escapeAssetText(e.message||''));console.error(e);}}

function goOrdersFilter(status='',work=''){const btn=document.querySelector('.nav-btn[data-view="orders"]');if(btn)btn.click();const statusSel=document.getElementById('ordersStatusFilter'),workSel=document.getElementById('ordersWorkFilter');if(statusSel)statusSel.value=status||'';if(workSel)workSel.value=work||'';filterOrdersTable();}
function goCompletedOrders(){const btn=document.querySelector('.nav-btn[data-view="completed"]');if(btn)btn.click();}
async function setOrderProjectWork(orderId){if(!assertCanWrite())return;document.getElementById('modalContent').innerHTML=`<h2>Definir obra da OP</h2><div class="form-group"><label>Obra</label><select id="order-work-select"><option value="">Selecione</option><option value="PRT">PRT</option><option value="PRL">PRL</option></select></div><div class="form-actions"><button class="btn" onclick="closeModal()">Cancelar</button><button class="btn primary" onclick="saveOrderProjectWork('${orderId}')">Salvar</button></div>`;document.getElementById('modal').classList.remove('hidden');}
async function saveOrderProjectWork(orderId){const work=document.getElementById('order-work-select')?.value||'';if(!work){toast('Selecione PRT ou PRL.',false);return;}try{const metaRows=await api('/api/custom-records/order-meta?parentId='+encodeURIComponent(orderId)),m=metaRows[0]||{};await api('/api/custom-records/order-meta',{method:'POST',body:JSON.stringify({...m,id:m.id||m.Id||crypto.randomUUID(),parentId:orderId,projectWork:work,updatedAt:new Date().toISOString()})});closeModal();toast('Obra da OP atualizada.');showOrder(orderId);loadOrders();loadDashboard();if(typeof loadOpImageBoard==='function')loadOpImageBoard();}catch(e){toast('Não foi possível salvar a obra: '+e.message,false);}}

/* ===== Mão de obra / horas na OP ===== */
function addOrderLabor(orderId){
  const defaultWorker = (typeof getOperatorIdentity==='function' && getOperatorIdentity()) || (getSession()?.user) || '';
  const safe = (defaultWorker||'').replace(/"/g,'&quot;');
  document.getElementById('modalContent').innerHTML = `
    <h2>Registrar mão de obra</h2>
    <div class="form-group"><label>Quem trabalhou</label><input id="labor-worker" value="${safe}" placeholder="Nome ou crachá" /></div>
    <div class="form-group"><label>Função</label>
      <select id="labor-role">
        <option value="Soldador">Soldador</option>
        <option value="Montador">Montador</option>
        <option value="Caldeireiro">Caldeireiro</option>
        <option value="Ajudante">Ajudante</option>
        <option value="Inspetor">Inspetor</option>
        <option value="Operador de máquina">Operador de máquina</option>
        <option value="Pintor">Pintor</option>
        <option value="Supervisor">Supervisor</option>
        <option value="Outro">Outro</option>
      </select>
    </div>
    <div class="form-group"><label>Função (se Outro)</label><input id="labor-role-other" placeholder="Descreva a função" /></div>
    <div class="form-group"><label>Horas trabalhadas</label><input id="labor-hours" type="number" min="0.25" step="0.25" placeholder="Ex.: 8" /></div>
    <div class="form-group"><label>Data</label><input id="labor-date" type="date" /></div>
    <div class="form-group"><label>Observações</label><input id="labor-notes" placeholder="Opcional" /></div>
    <div class="form-actions">
      <button class="btn" onclick="closeModal()">Cancelar</button>
      <button class="btn primary" onclick="submitOrderLabor('${orderId}')">Salvar</button>
    </div>`;
  document.getElementById('modal').classList.remove('hidden');
  const d = document.getElementById('labor-date');
  if(d) d.value = new Date().toISOString().slice(0,10);
}
async function submitOrderLabor(orderId){
  if(!assertCanWrite()) return;
  const workerName = (document.getElementById('labor-worker')?.value||'').trim();
  let role = document.getElementById('labor-role')?.value || '';
  const other = (document.getElementById('labor-role-other')?.value||'').trim();
  if(role==='Outro' && other) role = other;
  const hours = parseFloat(document.getElementById('labor-hours')?.value||'');
  const workDate = document.getElementById('labor-date')?.value || '';
  const notes = (document.getElementById('labor-notes')?.value||'').trim();
  if(!workerName){ toast('Informe quem trabalhou', false); return; }
  if(!role){ toast('Informe a função', false); return; }
  if(!hours || hours<=0){ toast('Informe as horas trabalhadas', false); return; }
  try{
    setLoading(true);
    await api('/api/custom-records/order-labor', {
      method:'POST',
      body: JSON.stringify({
        id: crypto.randomUUID(),
        parentId: orderId,
        workerName,
        role,
        hours,
        workDate,
        notes,
        createdAt: new Date().toISOString(),
        createdBy: getSession()?.user || workerName
      })
    });
    closeModal();
    toast('Horas registradas');
    logAudit('mao_obra', orderId, workerName + ' · ' + role + ' · ' + hours + 'h');
    if(typeof showOrder==='function') showOrder(orderId);
    if(typeof openOperatorOrder==='function' && typeof _operatorSelectedId!=='undefined' && _operatorSelectedId===orderId) openOperatorOrder(orderId, false);
  }catch(e){
    toast(e.message||String(e), false);
  }finally{
    setLoading(false);
  }
}
async function deleteOrderLabor(recordId, orderId){
  if(!assertCanWrite()) return;
  if(!(await modalConfirm('Excluir este apontamento de horas?'))) return;
  try{
    await api('/api/custom-records/order-labor/'+encodeURIComponent(recordId), { method:'DELETE' });
    toast('Apontamento excluído');
    if(typeof showOrder==='function') showOrder(orderId);
    if(typeof openOperatorOrder==='function' && typeof _operatorSelectedId!=='undefined' && _operatorSelectedId===orderId) openOperatorOrder(orderId, false);
  }catch(e){
    toast(e.message||String(e), false);
  }
}

/* ===== Tabela de preços + relatório de mão de obra ===== */
const TF_DEFAULT_LABOR_ROLES = [
  'Soldador','Montador','Caldeireiro','Ajudante','Inspetor',
  'Operador de máquina','Pintor','Supervisor','Outro'
];

let _laborRatesCache = null; // { role: rate }
let _laborReportCache = null; // { entries, ordersById }

async function loadLaborRatesMap(force){
  if(!force && _laborRatesCache) return _laborRatesCache;
  try{
    const rows = await api('/api/custom-records/labor-rates').catch(()=>[]);
    const map = {};
    (rows||[]).forEach(r=>{
      const role = r.role || r.Role || r.name || '';
      const rate = parseFloat(r.hourlyRate ?? r.rate ?? r.HourlyRate ?? 0);
      if(role) map[role] = rate;
    });
    // ensure defaults exist in map for UI (rate 0 if missing)
    TF_DEFAULT_LABOR_ROLES.forEach(role=>{ if(map[role]==null) map[role]=map[role]||0; });
    _laborRatesCache = map;
    return map;
  }catch(e){
    _laborRatesCache = {};
    return _laborRatesCache;
  }
}

async function loadLaborRatesUI(){
  const host = document.getElementById('laborRatesList');
  if(!host) return;
  host.innerHTML = '<div class="list-item">Carregando…</div>';
  try{
    const rows = await api('/api/custom-records/labor-rates').catch(()=>[]);
    const map = {};
    (rows||[]).forEach(r=>{
      map[r.role||r.Role||r.name] = r;
    });
    _laborRatesCache = {};
    (rows||[]).forEach(r=>{
      const role = r.role||r.Role||r.name;
      if(role) _laborRatesCache[role] = parseFloat(r.hourlyRate??r.rate??0)||0;
    });

    const roles = Array.from(new Set([...TF_DEFAULT_LABOR_ROLES, ...Object.keys(map)])).sort((a,b)=>a.localeCompare(b,'pt-BR'));
    host.innerHTML = roles.map(role=>{
      const row = map[role];
      const rate = row ? (row.hourlyRate??row.rate??0) : (_laborRatesCache[role]||0);
      const id = row ? (row.id||row.Id) : '';
      return `<div class="list-item labor-rate-row">
        <div class="db-summary-line">
          <strong>${role}</strong>
          <span class="db-pct-badge">R$ ${Number(rate).toLocaleString('pt-BR',{minimumFractionDigits:2,maximumFractionDigits:2})}/h</span>
        </div>
        <div class="toolbar" style="margin-top:8px">
          <button class="btn sm" onclick="openLaborRateForm('${role.replace(/'/g,"\\'")}', ${Number(rate)||0}, '${id}')">Editar valor</button>
          ${id?`<button class="btn sm danger" onclick="deleteLaborRate('${id}')">Excluir</button>`:''}
        </div>
      </div>`;
    }).join('') || emptyState('Nenhuma função','Cadastre o valor da hora por função.');
  }catch(e){
    host.innerHTML = `<div class="list-item" style="color:var(--danger)">${e.message||e}</div>`;
  }
}

function openLaborRateForm(role='', rate=0, id=''){
  if(typeof assertCanWrite==='function' && !assertCanWrite()) return;
  const safeRole = (role||'').replace(/"/g,'&quot;');
  document.getElementById('modalContent').innerHTML = `
    <h2>${id?'Editar':'Cadastrar'} valor da hora</h2>
    <div class="form-group"><label>Função</label><input id="rate-role" value="${safeRole}" placeholder="Ex.: Soldador" list="rate-role-list" />
      <datalist id="rate-role-list">${TF_DEFAULT_LABOR_ROLES.map(r=>`<option value="${r}"></option>`).join('')}</datalist>
    </div>
    <div class="form-group"><label>Valor da hora (R$)</label><input id="rate-value" type="number" min="0" step="0.01" value="${Number(rate)||0}" /></div>
    <div class="form-actions">
      <button class="btn" onclick="closeModal()">Cancelar</button>
      <button class="btn primary" onclick="saveLaborRate('${id}')">Salvar</button>
    </div>`;
  document.getElementById('modal').classList.remove('hidden');
}

async function saveLaborRate(id){
  if(typeof assertCanWrite==='function' && !assertCanWrite()) return;
  const role = (document.getElementById('rate-role')?.value||'').trim();
  const hourlyRate = parseFloat(document.getElementById('rate-value')?.value||'');
  if(!role){ toast('Informe a função', false); return; }
  if(Number.isNaN(hourlyRate) || hourlyRate<0){ toast('Informe um valor de hora válido', false); return; }
  try{
    setLoading(true);
    // if no id, try find existing by role
    let rid = id;
    if(!rid){
      const rows = await api('/api/custom-records/labor-rates').catch(()=>[]);
      const hit = (rows||[]).find(r => String(r.role||r.Role||r.name||'').toLowerCase()===role.toLowerCase());
      if(hit) rid = hit.id||hit.Id;
    }
    await api('/api/custom-records/labor-rates', {
      method:'POST',
      body: JSON.stringify({
        id: rid || crypto.randomUUID(),
        parentId: 'global',
        role,
        hourlyRate,
        updatedAt: new Date().toISOString()
      })
    });
    _laborRatesCache = null;
    closeModal();
    toast('Valor da hora salvo');
    await loadLaborRatesUI();
  }catch(e){
    toast(e.message||String(e), false);
  }finally{
    setLoading(false);
  }
}

async function deleteLaborRate(id){
  if(typeof assertCanWrite==='function' && !assertCanWrite()) return;
  if(!(await modalConfirm('Excluir este valor de hora?'))) return;
  try{
    await api('/api/custom-records/labor-rates/'+encodeURIComponent(id), { method:'DELETE' });
    _laborRatesCache = null;
    toast('Removido');
    await loadLaborRatesUI();
  }catch(e){
    toast(e.message||String(e), false);
  }
}

function formatBRL(v){
  return 'R$ ' + (Number(v)||0).toLocaleString('pt-BR',{minimumFractionDigits:2,maximumFractionDigits:2});
}

async function loadLaborReport(){
  const byPerson = document.getElementById('laborByPerson');
  const byOrder = document.getElementById('laborByOrder');
  const detail = document.getElementById('laborDetailList');
  if(byPerson) byPerson.innerHTML = '<div class="list-item">Carregando…</div>';
  try{
    const [orders, entries, rates] = await Promise.all([
      api('/api/production-orders'),
      api('/api/custom-records/order-labor').catch(()=>[]),
      loadLaborRatesMap(true)
    ]);
    const ordersById = {};
    (orders||[]).forEach(o => { ordersById[o.id] = o; });

    // normalize entries with cost
    const norm = (entries||[]).map(e => {
      const hours = parseFloat(e.hours||e.Hours||0)||0;
      const role = e.role||e.Role||e.function||'';
      let rate = parseFloat(e.hourlyRate??e.rate??e.HourlyRate);
      if(Number.isNaN(rate) || rate==null) rate = rates[role] ?? 0;
      let total = parseFloat(e.totalCost??e.total??e.TotalCost);
      if(Number.isNaN(total) || total==null) total = hours * rate;
      const o = ordersById[e.parentId||e.ParentId] || {};
      return {
        ...e,
        workerName: e.workerName||e.WorkerName||e.name||'—',
        role,
        hours,
        hourlyRate: rate,
        totalCost: total,
        workDate: e.workDate||e.WorkDate||e.date||'',
        orderId: e.parentId||e.ParentId,
        orderNumber: o.orderNumber||'OP',
        projectWork: o.projectWork||'',
        product: o.productDescription||o.productCode||'',
        customer: o.customerName||''
      };
    });

    _laborReportCache = { entries: norm, ordersById, rates };
    renderLaborReports();
  }catch(e){
    toast(e.message||String(e), false);
    if(byPerson) byPerson.innerHTML = `<div class="list-item" style="color:var(--danger)">${e.message||e}</div>`;
  }
}

function getFilteredLaborEntries(){
  if(!_laborReportCache) return [];
  let list = _laborReportCache.entries.slice();
  const q = (document.getElementById('laborReportSearch')?.value||'').toLowerCase().trim();
  const work = document.getElementById('laborReportWork')?.value||'';
  if(work) list = list.filter(e => (e.projectWork||'')===work);
  if(q){
    list = list.filter(e =>
      [e.workerName,e.role,e.orderNumber,e.product,e.customer,e.notes||'']
        .join(' ').toLowerCase().includes(q)
    );
  }
  return list;
}

function renderLaborReports(){
  const list = getFilteredLaborEntries();
  const byPersonHost = document.getElementById('laborByPerson');
  const byOrderHost = document.getElementById('laborByOrder');
  const detailHost = document.getElementById('laborDetailList');
  const cards = document.getElementById('laborSummaryCards');

  // Summary
  const totalHours = list.reduce((s,e)=>s+e.hours,0);
  const totalCost = list.reduce((s,e)=>s+e.totalCost,0);
  const people = new Set(list.map(e=>e.workerName));
  const ops = new Set(list.map(e=>e.orderId));
  if(cards){
    cards.innerHTML = `
      <div class="card"><div class="label">Horas totais</div><div class="value">${totalHours.toLocaleString('pt-BR',{maximumFractionDigits:2})}</div></div>
      <div class="card success"><div class="label">Custo total mão de obra</div><div class="value" style="font-size:22px">${formatBRL(totalCost)}</div></div>
      <div class="card"><div class="label">Pessoas</div><div class="value">${people.size}</div></div>
      <div class="card"><div class="label">OPs com apontamento</div><div class="value">${ops.size}</div></div>`;
  }

  // By person
  const byPerson = {};
  list.forEach(e=>{
    const k = e.workerName;
    if(!byPerson[k]) byPerson[k] = { hours:0, cost:0, roles:{} };
    byPerson[k].hours += e.hours;
    byPerson[k].cost += e.totalCost;
    byPerson[k].roles[e.role] = (byPerson[k].roles[e.role]||0) + e.hours;
  });
  const personRows = Object.entries(byPerson).sort((a,b)=>b[1].cost-a[1].cost);
  if(byPersonHost){
    byPersonHost.innerHTML = personRows.length ? personRows.map(([name,v])=>`
      <div class="list-item">
        <div class="db-summary-line"><strong>${name}</strong><span class="db-pct-badge ok">${formatBRL(v.cost)}</span></div>
        <span>${v.hours.toLocaleString('pt-BR',{maximumFractionDigits:2})} h · ${Object.entries(v.roles).map(([r,h])=>r+': '+h+'h').join(' · ')}</span>
      </div>`).join('') : emptyState('Sem dados','Nenhum apontamento com os filtros atuais.');
  }

  // By OP
  const byOrder = {};
  list.forEach(e=>{
    const k = e.orderId||'—';
    if(!byOrder[k]) byOrder[k] = { hours:0, cost:0, orderNumber:e.orderNumber, product:e.product, projectWork:e.projectWork };
    byOrder[k].hours += e.hours;
    byOrder[k].cost += e.totalCost;
  });
  const orderRows = Object.entries(byOrder).sort((a,b)=>b[1].cost-a[1].cost);
  if(byOrderHost){
    byOrderHost.innerHTML = orderRows.length ? orderRows.map(([id,v])=>`
      <div class="list-item clickable-row" onclick="showOrder && showOrder('${id}')">
        <div class="db-summary-line"><strong>${v.orderNumber}</strong><span class="db-pct-badge ok">${formatBRL(v.cost)}</span></div>
        <span><span class="project-work-badge ${v.projectWork==='PRL'?'prl':'prt'}">${v.projectWork||'Obra'}</span> ${v.product||''} · ${v.hours.toLocaleString('pt-BR',{maximumFractionDigits:2})} h</span>
      </div>`).join('') : emptyState('Sem dados','Nenhum apontamento com os filtros atuais.');
  }

  // Detail
  if(detailHost){
    const sorted = list.slice().sort((a,b)=>String(b.workDate).localeCompare(String(a.workDate)));
    detailHost.innerHTML = sorted.length ? sorted.map(e=>`
      <div class="list-item">
        <div class="db-summary-line">
          <strong>${e.workerName} · ${e.role}</strong>
          <span class="db-pct-badge">${formatBRL(e.totalCost)}</span>
        </div>
        <span>${e.orderNumber} · ${e.hours} h × ${formatBRL(e.hourlyRate)}/h · ${e.workDate?datePt(e.workDate):'—'} · ${e.product||''}</span>
      </div>`).join('') : emptyState('Sem apontamentos','Registre horas nas OPs para ver o detalhamento.');
  }
}

function exportLaborCsv(){
  const list = getFilteredLaborEntries();
  if(!list.length){ toast('Nada para exportar', false); return; }
  const header = ['OP','Obra','Produto','Cliente','Pessoa','Funcao','Horas','ValorHora','Total','Data','Observacoes'];
  const rows = list.map(e=>[
    e.orderNumber, e.projectWork, e.product, e.customer, e.workerName, e.role,
    e.hours, e.hourlyRate, e.totalCost, e.workDate, (e.notes||e.Notes||'').replace(/\n/g,' ')
  ]);
  const esc = v => {
    const s = String(v??'');
    return /[";\n]/.test(s) ? '"'+s.replace(/"/g,'""')+'"' : s;
  };
  const csv = [header, ...rows].map(r=>r.map(esc).join(';')).join('\n');
  const blob = new Blob(['\ufeff'+csv], {type:'text/csv;charset=utf-8'});
  const a = document.createElement('a');
  a.href = URL.createObjectURL(blob);
  a.download = `tankflow_horas_custos_${new Date().toISOString().slice(0,10)}.csv`;
  a.click();
  URL.revokeObjectURL(a.href);
  toast('CSV exportado');
}

/* sobrescreve formulário de apontamento para incluir valor da hora e total */
function addOrderLabor(orderId){
  const defaultWorker = (typeof getOperatorIdentity==='function' && getOperatorIdentity()) || (getSession()?.user) || '';
  const safe = (defaultWorker||'').replace(/"/g,'&quot;');
  const roles = TF_DEFAULT_LABOR_ROLES.slice();
  document.getElementById('modalContent').innerHTML = `
    <h2>Registrar mão de obra</h2>
    <div class="form-group"><label>Quem trabalhou</label><input id="labor-worker" value="${safe}" placeholder="Nome ou crachá" /></div>
    <div class="form-group"><label>Função</label>
      <select id="labor-role" onchange="onLaborRoleChanged()">
        ${roles.map(r=>`<option value="${r}">${r}</option>`).join('')}
      </select>
    </div>
    <div class="form-group"><label>Função (se Outro)</label><input id="labor-role-other" placeholder="Descreva a função" oninput="onLaborRoleChanged()" /></div>
    <div class="form-group"><label>Horas trabalhadas</label><input id="labor-hours" type="number" min="0.25" step="0.25" placeholder="Ex.: 8" oninput="updateLaborCostPreview()" /></div>
    <div class="form-group"><label>Valor da hora (R$)</label><input id="labor-rate" type="number" min="0" step="0.01" placeholder="0,00" oninput="updateLaborCostPreview()" /></div>
    <div class="form-group"><label>Total calculado</label><input id="labor-total" type="text" readonly value="R$ 0,00" /></div>
    <div class="form-group"><label>Data</label><input id="labor-date" type="date" /></div>
    <div class="form-group"><label>Observações</label><input id="labor-notes" placeholder="Opcional" /></div>
    <div class="form-actions">
      <button class="btn" onclick="closeModal()">Cancelar</button>
      <button class="btn primary" onclick="submitOrderLabor('${orderId}')">Salvar</button>
    </div>`;
  document.getElementById('modal').classList.remove('hidden');
  const d = document.getElementById('labor-date');
  if(d) d.value = new Date().toISOString().slice(0,10);
  // prefill rate
  onLaborRoleChanged();
}

async function onLaborRoleChanged(){
  const select = document.getElementById('labor-role');
  let role = select?.value || '';
  const other = (document.getElementById('labor-role-other')?.value||'').trim();
  if(role==='Outro' && other) role = other;
  const rates = await loadLaborRatesMap(false);
  const rate = rates[role] ?? rates[select?.value] ?? 0;
  const rateEl = document.getElementById('labor-rate');
  if(rateEl && (rateEl.value==='' || rateEl.dataset.autofill!=='0')){
    rateEl.value = rate || '';
    rateEl.dataset.autofill = '1';
  }
  updateLaborCostPreview();
}

function updateLaborCostPreview(){
  const hours = parseFloat(document.getElementById('labor-hours')?.value||0)||0;
  const rate = parseFloat(document.getElementById('labor-rate')?.value||0)||0;
  const total = hours * rate;
  const el = document.getElementById('labor-total');
  if(el) el.value = formatBRL(total);
}

async function submitOrderLabor(orderId){
  if(!assertCanWrite()) return;
  const workerName = (document.getElementById('labor-worker')?.value||'').trim();
  let role = document.getElementById('labor-role')?.value || '';
  const other = (document.getElementById('labor-role-other')?.value||'').trim();
  if(role==='Outro' && other) role = other;
  const hours = parseFloat(document.getElementById('labor-hours')?.value||'');
  let hourlyRate = parseFloat(document.getElementById('labor-rate')?.value||'');
  if(Number.isNaN(hourlyRate)) hourlyRate = 0;
  const totalCost = (hours||0) * hourlyRate;
  const workDate = document.getElementById('labor-date')?.value || '';
  const notes = (document.getElementById('labor-notes')?.value||'').trim();
  if(!workerName){ toast('Informe quem trabalhou', false); return; }
  if(!role){ toast('Informe a função', false); return; }
  if(!hours || hours<=0){ toast('Informe as horas trabalhadas', false); return; }
  try{
    setLoading(true);
    await api('/api/custom-records/order-labor', {
      method:'POST',
      body: JSON.stringify({
        id: crypto.randomUUID(),
        parentId: orderId,
        workerName,
        role,
        hours,
        hourlyRate,
        totalCost,
        workDate,
        notes,
        createdAt: new Date().toISOString(),
        createdBy: getSession()?.user || workerName
      })
    });
    // if rate typed and role has no saved rate, offer is already saved on entry; optionally upsert rate table
    const rates = await loadLaborRatesMap(false);
    if((rates[role]==null || rates[role]===0) && hourlyRate>0){
      try{
        await api('/api/custom-records/labor-rates', {
          method:'POST',
          body: JSON.stringify({
            id: crypto.randomUUID(),
            parentId: 'global',
            role,
            hourlyRate,
            updatedAt: new Date().toISOString()
          })
        });
        _laborRatesCache = null;
      }catch(_){}
    }
    closeModal();
    toast(`Horas registradas · ${formatBRL(totalCost)}`);
    logAudit('mao_obra', orderId, `${workerName} · ${role} · ${hours}h · ${formatBRL(totalCost)}`);
    const detail = document.getElementById('orderDetail');
    if (detail) detail.classList.remove('hidden');
    try {
      if (typeof showOrder === 'function') await showOrder(orderId);
    } catch (err) {
      console.warn(err);
      toast('Horas salvas, mas houve erro ao atualizar a OP: ' + (err.message || err), false);
    }
    try { if (typeof loadOrders === 'function') loadOrders(); } catch (_) {}
    if (typeof openOperatorOrder === 'function' && typeof _operatorSelectedId !== 'undefined' && _operatorSelectedId === orderId) {
      try { await openOperatorOrder(orderId, false); } catch (_) {}
    }
    _laborReportCache = null;
  }catch(e){
    toast(e.message||String(e), false);
  }finally{
    setLoading(false);
  }
}


function closeOrderDetail(){
  const el = document.getElementById('orderDetail');
  if(!el) return;
  el.classList.add('hidden');
  el.style.display = 'none';
  el.innerHTML = '';
}

/* ===== Etapa 1: Central de pendências + custos no Dashboard ===== */

function _pendBadge(id, n){
  const el = document.getElementById(id);
  if(!el) return;
  el.textContent = String(n);
  el.classList.toggle('hidden', !n);
}

function filterPendenciasLists(){
  const q = (document.getElementById('pendenciasSearch')?.value || '').toLowerCase().trim();
  const work = document.getElementById('pendenciasWork')?.value || '';
  document.querySelectorAll('#view-pendencias .list .list-item[data-pend]').forEach(el => {
    const text = (el.dataset.pend || el.textContent || '').toLowerCase();
    const w = el.dataset.work || '';
    const okQ = !q || text.includes(q);
    const okW = !work || w === work;
    el.style.display = (okQ && okW) ? '' : 'none';
  });
}

async function _quickDataBookPct(orderId){
  // Regra única de contagem (anexo manual + vínculo automático): js/databook-checklist.js
  if(typeof getDataBookStats==='function'){ try{ return await getDataBookStats(orderId); }catch{} }
  try{
    const model = await getOrderDataBookModel(orderId);
    const keys = new Set(model.keys || dataBookDocCategories.map(c => c.key));
    const cats = dataBookDocCategories.filter(c => keys.has(c.key));
    if(!cats.length) return { pct: 100, filled: 0, total: 0, missing: [] };
    let filled = 0;
    const missing = [];
    // parallel checks
    await Promise.all(cats.map(async c => {
      try{
        const files = await api(`/api/attachments/databook-docs/${orderId}?category=${encodeURIComponent(c.key)}`);
        if(files && files.length) filled++;
        else missing.push(c.label);
      }catch{
        missing.push(c.label);
      }
    }));
    const pct = Math.round(filled * 100 / cats.length);
    return { pct, filled, total: cats.length, missing };
  }catch{
    return { pct: 0, filled: 0, total: 0, missing: [] };
  }
}

async function loadPendencias(){
  const lateHost = document.getElementById('pendLateList');
  const docHost = document.getElementById('pendDocList');
  const ncrHost = document.getElementById('pendNcrList');
  const valHost = document.getElementById('pendValList');
  const laborHost = document.getElementById('pendLaborBox');
  const cards = document.getElementById('pendenciasSummaryCards');
  if(lateHost) lateHost.innerHTML = '<div class="list-item">Carregando…</div>';

  try{
    const today = new Date(new Date().toDateString());
    const [orders, states, hiddenCompleted, ncrs, laborEntries] = await Promise.all([
      api('/api/production-orders'),
      api('/api/custom-records/archive-state'),
      api('/api/custom-records/completed-hidden'),
      api('/api/non-conformances').catch(()=>[]),
      api('/api/custom-records/order-labor').catch(()=>[])
    ]);

    const hiddenIds = new Set((hiddenCompleted||[]).map(r => r.parentId || r.ParentId));
    const reopenedIds = new Set((states||[]).filter(st => (st.status||st.Status)==='reopened').map(st => st.parentId||st.ParentId));
    const active = (orders||[]).filter(o => (o.status !== 'Completed' || reopenedIds.has(o.id)) && !hiddenIds.has(o.id));

    // Late OPs
    const late = [];
    active.forEach(o => {
      const end = o.dateEnd ? new Date(o.dateEnd + 'T00:00:00') : null;
      if(end && !Number.isNaN(end.getTime()) && end < today && o.status !== 'Completed'){
        const days = Math.max(1, Math.round((today - end) / 86400000));
        late.push({ o, days });
      }
    });
    late.sort((a,b) => b.days - a.days);

    if(lateHost){
      lateHost.innerHTML = late.length ? late.map(({o, days}) => `
        <div class="list-item clickable-row" data-pend="${o.orderNumber} ${o.customerName||''} ${o.productDescription||''}" data-work="${o.projectWork||''}" onclick="document.querySelector('.nav-btn[data-view=orders]')?.click(); setTimeout(()=>showOrder && showOrder('${o.id}'), 200)">
          <div class="db-summary-line"><strong>${o.orderNumber}</strong><span class="late-days">${days}d atraso</span></div>
          <span><span class="project-work-badge ${o.projectWork==='PRL'?'prl':'prt'}">${o.projectWork||'Obra'}</span> ${o.productDescription||o.productCode||''} · Fim ${datePt(o.dateEnd)}</span>
        </div>`).join('') : emptyState('Nenhuma OP atrasada','Tudo dentro do prazo.');
    }
    _pendBadge('pendLateBadge', late.length);

    // NCRs
    const openNcrs = (ncrs||[]).filter(n => {
      const s = String(n.status||n.Status||'');
      return s && s !== 'Closed' && s !== 'Fechada';
    });
    if(ncrHost){
      ncrHost.innerHTML = openNcrs.length ? openNcrs.map(n => {
        const sev = n.severity || n.Severity || '';
        const isCrit = String(sev).toLowerCase().includes('crit');
        return `<div class="list-item" data-pend="${n.ncrNumber||n.NcrNumber||''} ${n.description||n.Description||''}">
          <div class="db-summary-line"><strong>${n.ncrNumber||n.NcrNumber||'NCR'}</strong><span class="db-pct-badge ${isCrit?'empty':'partial'}">${sev||'—'}</span></div>
          <span>${n.status||n.Status||''} · ${(n.description||n.Description||'').toString().slice(0,120)}</span>
        </div>`;
      }).join('') : emptyState('Nenhuma NCR aberta','Sem não conformidades pendentes.');
    }
    _pendBadge('pendNcrBadge', openNcrs.length);

    // Validades — reuse dashboard loaders if available
    if(valHost){
      valHost.innerHTML = '<div class="list-item">Verificando validades…</div>';
      try{
        // Prefer existing DOM content after loading validity into a temp approach
        if(typeof loadValidityAlerts === 'function'){
          // loadValidityAlerts writes to dashValidityAlerts; copy after
          const prev = document.getElementById('dashValidityAlerts');
          await loadValidityAlerts();
          const html = prev ? prev.innerHTML : '';
          // Also external equipment
          if(typeof loadExternalEquipmentDashboard === 'function') await loadExternalEquipmentDashboard();
          const ext = document.getElementById('dashExternalEquipment');
          const parts = [];
          if(html && !html.includes('Tudo em dia') && !html.includes('Nenhum')) parts.push(html);
          if(ext && ext.innerHTML && !ext.innerHTML.includes('Nenhum') && !ext.innerHTML.includes('Carregando')){
            parts.push('<div class="muted" style="margin:8px 0 4px">Equipamentos externos</div>' + ext.innerHTML);
          }
          valHost.innerHTML = parts.join('') || emptyState('Validades em dia','Nenhum alerta de calibração/manutenção no momento.');
          const n = valHost.querySelectorAll('.list-item, .validity-alert').length;
          const empty = (valHost.textContent||'').includes('em dia') || (valHost.textContent||'').includes('Nenhum');
          _pendBadge('pendValBadge', empty ? 0 : n);
        } else {
          valHost.innerHTML = emptyState('Indisponível','Módulo de validades não carregado.');
          _pendBadge('pendValBadge', 0);
        }
      }catch(e){
        valHost.innerHTML = `<div class="list-item" style="color:var(--danger)">${e.message||e}</div>`;
        _pendBadge('pendValBadge', 0);
      }
    }

    // Data Book incompleto (limit to 40 active OPs)
    if(docHost){
      docHost.innerHTML = '<div class="list-item">Calculando documentação…</div>';
      const sample = active.slice(0, 40);
      const incomplete = [];
      for(let i=0;i<sample.length;i+=4){
        const batch = sample.slice(i,i+4);
        await Promise.all(batch.map(async o => {
          const info = await _quickDataBookPct(o.id);
          if(info.total > 0 && info.pct < 100){
            incomplete.push({ o, info });
          }
        }));
      }
      incomplete.sort((a,b) => a.info.pct - b.info.pct);
      docHost.innerHTML = incomplete.length ? incomplete.map(({o, info}) => `
        <div class="list-item clickable-row" data-pend="${o.orderNumber} databook ${info.pct}" data-work="${o.projectWork||''}"
          onclick="document.querySelector('.nav-btn[data-view=databookdocs]')?.click()">
          <div class="db-summary-line"><strong>${o.orderNumber}</strong><span class="db-pct-badge ${info.pct===0?'empty':'partial'}">${info.pct}%</span></div>
          <span>${info.filled}/${info.total} pastas · Faltam: ${(info.missing||[]).slice(0,4).join(', ')}${(info.missing||[]).length>4?'…':''}</span>
        </div>`).join('') : emptyState('Documentação em dia','Nenhuma OP ativa com Data Book incompleto (amostra).');
      _pendBadge('pendDocBadge', incomplete.length);
    }

    // Labor cost summary
    const ordersById = {};
    (orders||[]).forEach(o => ordersById[o.id]=o);
    let totalHours = 0, totalCost = 0;
    (laborEntries||[]).forEach(e => {
      const h = parseFloat(e.hours||e.Hours||0)||0;
      const rate = parseFloat(e.hourlyRate??e.rate??0)||0;
      const cost = parseFloat(e.totalCost??e.total??(h*rate))||0;
      totalHours += h;
      totalCost += cost;
    });
    if(laborHost){
      laborHost.innerHTML = `
        <div class="list-item"><strong>Total de horas apontadas</strong><span>${totalHours.toLocaleString('pt-BR',{maximumFractionDigits:2})} h</span></div>
        <div class="list-item"><strong>Custo total de mão de obra</strong><span>${typeof formatBRL==='function'?formatBRL(totalCost):('R$ '+totalCost.toFixed(2))}</span></div>
        <div class="list-item"><button class="btn sm primary" onclick="document.querySelector('.nav-btn[data-view=labor]')?.click()">Abrir Horas e custos</button></div>`;
    }

    const valN = parseInt(document.getElementById('pendValBadge')?.textContent||'0',10)||0;
    const docN = parseInt(document.getElementById('pendDocBadge')?.textContent||'0',10)||0;
    if(cards){
      cards.innerHTML = `
        <div class="card hold"><div class="label">OPs atrasadas</div><div class="value">${late.length}</div></div>
        <div class="card ${docN?'warning':''}"><div class="label">Data Book incompleto</div><div class="value">${docN}</div></div>
        <div class="card ${openNcrs.length?'hold':''}"><div class="label"></div><div class="value">${openNcrs.length}</div></div>
        <div class="card ${valN?'warning':''}"><div class="label">Validades / equipamentos</div><div class="value">${valN}</div></div>
        <div class="card success"><div class="label">Custo mão de obra</div><div class="value" style="font-size:20px">${typeof formatBRL==='function'?formatBRL(totalCost):('R$ '+totalCost.toFixed(2))}</div><div class="card-foot muted">${totalHours.toLocaleString('pt-BR',{maximumFractionDigits:1})} h apontadas</div></div>`;
    }

    filterPendenciasLists();
  }catch(e){
    toast('Erro ao carregar pendências: '+(e.message||e), false);
    if(lateHost) lateHost.innerHTML = `<div class="list-item" style="color:var(--danger)">${e.message||e}</div>`;
  }
}

/** Complemento do Dashboard: custos + faixa de pendências (leve) */
async function enrichDashboardManagement(orders, lateCount){
  const costHost = document.getElementById('dashCostCards');
  const strip = document.getElementById('dashPendenciasStrip');
  try{
    const [laborEntries, ncrs] = await Promise.all([
      api('/api/custom-records/order-labor').catch(()=>[]),
      api('/api/non-conformances').catch(()=>[])
    ]);
    let totalHours = 0, totalCost = 0;
    (laborEntries||[]).forEach(e => {
      const h = parseFloat(e.hours||e.Hours||0)||0;
      const rate = parseFloat(e.hourlyRate??e.rate??0)||0;
      const cost = parseFloat(e.totalCost??e.total??(h*rate))||0;
      totalHours += h;
      totalCost += cost;
    });
    const openNcrs = (ncrs||[]).filter(n => {
      const s = String(n.status||n.Status||'');
      return s && s !== 'Closed' && s !== 'Fechada';
    }).length;

    if(costHost){
      costHost.innerHTML = `
        <div class="card success"><div class="label">Custo mão de obra</div><div class="value" style="font-size:22px">${typeof formatBRL==='function'?formatBRL(totalCost):('R$ '+totalCost.toFixed(2))}</div><div class="card-foot muted">${totalHours.toLocaleString('pt-BR',{maximumFractionDigits:1})} h</div></div>
        <div class="card ${openNcrs?'hold':''}"><div class="label"></div><div class="value">${openNcrs}</div></div>
        <div class="card ${lateCount?'hold':''} clickable" onclick="document.querySelector('.nav-btn[data-view=pendencias]')?.click()"><div class="label">OPs atrasadas</div><div class="value">${lateCount||0}</div><div class="card-foot muted">Ver central de pendências</div></div>
        <div class="card clickable" onclick="document.querySelector('.nav-btn[data-view=labor]')?.click()"><div class="label">Horas & custos</div><div class="value" style="font-size:18px">Abrir</div><div class="card-foot muted">Relatório completo</div></div>`;
    }

    if(strip){
      const items = [];
      if(lateCount) items.push(`<div class="list-item clickable-row" onclick="document.querySelector('.nav-btn[data-view=pendencias]')?.click()"><strong>${lateCount} OP(s) atrasada(s)</strong><span>Priorize prazos na Central de pendências</span></div>`);
      if(openNcrs) items.push(`<div class="list-item clickable-row" onclick="document.querySelector('.nav-btn[data-view=pendencias]')?.click()"><strong>${openNcrs} NCR(s) aberta(s)</strong><span>Qualidade exige ação</span></div>`);
      items.push(`<div class="list-item clickable-row" onclick="document.querySelector('.nav-btn[data-view=labor]')?.click()"><strong>Mão de obra: ${typeof formatBRL==='function'?formatBRL(totalCost):('R$ '+totalCost.toFixed(2))}</strong><span>${totalHours.toLocaleString('pt-BR',{maximumFractionDigits:1})} h apontadas no sistema</span></div>`);
      if(!lateCount && !openNcrs) items.unshift(`<div class="list-item"><strong>Sem alertas críticos de atraso/NCR</strong><span>Continue acompanhando documentação e validades</span></div>`);
      strip.innerHTML = items.join('');
    }
  }catch(e){
    if(strip) strip.innerHTML = `<div class="list-item" style="color:var(--danger)">Não foi possível carregar custos/pendências: ${e.message||e}</div>`;
  }
}


/* ===== PWA install + modo app ===== */
let _deferredPwaPrompt = null;

window.addEventListener('beforeinstallprompt', (e) => {
  e.preventDefault();
  _deferredPwaPrompt = e;
  const banner = document.getElementById('pwaInstallBanner');
  if (banner) banner.classList.remove('hidden');
});

window.addEventListener('appinstalled', () => {
  _deferredPwaPrompt = null;
  const banner = document.getElementById('pwaInstallBanner');
  if (banner) banner.classList.add('hidden');
  try { toast('TankFlow instalado neste aparelho'); } catch (_) {}
});

async function promptPwaInstall(){
  if (!_deferredPwaPrompt) {
    // iOS / já instalado
    const isIos = /iphone|ipad|ipod/i.test(navigator.userAgent);
    if (isIos) {
      toast('No iPhone: Compartilhar → Adicionar à Tela de Início', true);
      return;
    }
    toast('Instalação indisponível neste navegador ou já instalado', false);
    return;
  }
  try {
    _deferredPwaPrompt.prompt();
    const choice = await _deferredPwaPrompt.userChoice;
    _deferredPwaPrompt = null;
    const banner = document.getElementById('pwaInstallBanner');
    if (banner) banner.classList.add('hidden');
    if (choice && choice.outcome === 'accepted') toast('Instalando…');
  } catch (e) {
    toast(e.message || String(e), false);
  }
}

(function markStandalone(){
  const standalone = window.matchMedia('(display-mode: standalone)').matches
    || window.navigator.standalone === true;
  if (standalone) document.body.classList.add('tf-standalone');
})();

// Restaura a sessão ao abrir/recarregar a página (antes o login aparecia de novo a cada F5).
(async function restoreSession(){
  const s=getSession();
  if(!s||!s.token){clearSession();return;}
  try{
    const res=await fetch(API+'/api/auth/me',{headers:{'X-TankFlow-Session':s.token}});
    if(!res.ok){clearSession();document.getElementById('loginGate')?.classList.remove('hidden');return;}
    const me=await res.json().catch(()=>({}));
    setSession({...s,user:me.user||s.user,role:me.role||s.role});
    requireAuth();
    const active=document.querySelector('.nav-btn.active');
    if(active)loadView(active.dataset.view);
  }catch(_){ /* servidor indisponível: mantém a tela de login */ }
})();

