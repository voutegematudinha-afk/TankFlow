const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');

const app = fs.readFileSync('src/TankFlow.API/wwwroot/js/app.main.js', 'utf8');
const source = app.slice(app.indexOf('function opBoardStatus('), app.indexOf('// Atualização periódica automática do painel'));
const drawn = [];
const ctx = {
  measureText: value => ({width: String(value).length * 8}),
  fillText: value => drawn.push(String(value)), fillRect() {}, beginPath() {}, moveTo() {},
  arcTo() {}, closePath() {}, fill() {}, drawImage() {}
};
const clicked = [];
const elements = {
  opImageCanvas: { dataset:{}, getContext:() => ctx, toBlob: callback => callback({}) },
  opImageBoardInfo: {}, opBoardPage: {}, opBoardPrev: {}, opBoardNext: {}, opBoardAuto: {checked:false}
};
let data = [], fail = false, timer = null;
const sandbox = {
  document:{getElementById:id=>elements[id], createElement:()=>({click(){clicked.push(this.download)}})},
  api:async()=>{if(fail)throw Error('conexão');return data},
  Image:class {constructor(){this.naturalWidth=100;this.naturalHeight=100} decode(){return Promise.resolve()}},
  datePt:x=>x||'—',
  setInterval:fn=>{timer=fn;return 1}, clearInterval:()=>{timer=null}, setTimeout:()=>{},
  URL:{createObjectURL:()=> 'blob:demo',revokeObjectURL(){}}, toast() {}
};
vm.createContext(sandbox);
vm.runInContext(source,sandbox);
const row = number => ({orderNumber:'OP-'+String(number).padStart(3,'0'),status:'Released',
  productDescription:'Tanque',dateStart:'2020-01-01',dateEnd:'2099-01-01'});

(async()=>{
  for (const count of [0,1,32,33,64,65,70]) {
    data=Array.from({length:count},(_,i)=>row(i+1));
    await sandbox.loadOpImageBoard();
    sandbox.moveOpBoardPage(-100);
    const pages=Math.max(1,Math.ceil(count/32));
    assert.equal(elements.opBoardPage.textContent,'Página 1 de '+pages);
    const seen=[];
    for(let page=0;page<pages;page++){
      drawn.length=0;
      sandbox.moveOpBoardPage(page?1:0);
      assert.equal(elements.opBoardPage.textContent,'Página '+(page+1)+' de '+pages);
      const orders=drawn.filter(t=>/^OP-\d{3}$/.test(t));
      assert(orders.length<=32);
      seen.push(...orders);
      sandbox.downloadOpImageBoard();
      assert(clicked.at(-1).includes('pagina-'+(page+1)+'-de-'+pages));
    }
    assert.deepEqual(seen,data.map(x=>x.orderNumber));
    assert.equal(elements.opBoardNext.disabled,true);
  }
  elements.opBoardAuto.checked=true;
  sandbox.setOpBoardAuto();
  assert.equal(typeof timer,'function');
  timer();
  assert.equal(elements.opBoardPage.textContent,'Página 1 de 3');
  sandbox.stopOpBoardAuto();
  assert.equal(timer,null);
  assert.equal(elements.opBoardAuto.checked,false);
  sandbox.moveOpBoardPage(2);
  data=[row(1)];
  await sandbox.loadOpImageBoard();
  assert.equal(elements.opBoardPage.textContent,'Página 1 de 1');
  fail=true;
  await sandbox.loadOpImageBoard();
  assert.match(elements.opImageBoardInfo.textContent,/Falha na atualização/);
  console.log('Paginação, PNG por página, atualização, falha e rotação: aprovados.');
})().catch(error=>{console.error(error);process.exitCode=1});
