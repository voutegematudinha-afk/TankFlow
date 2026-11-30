/* TankFlow — Menu compacto e favoritos (preferência local do navegador) */
(function(){
  'use strict';
  const KEY='tankflow_menu_favorites_v1';
  const nav=document.querySelector('.sidebar-nav');
  if(!nav)return;
  let favorites=[];
  try{favorites=JSON.parse(localStorage.getItem(KEY)||'[]');if(!Array.isArray(favorites))favorites=[];}catch(_){favorites=[];}
  const save=()=>{try{localStorage.setItem(KEY,JSON.stringify(favorites));}catch(_){}};
  const titleFor=(btn)=>btn.textContent.replace(/\s*[☆★]\s*$/,'').trim();
  nav.querySelectorAll('.nav-btn').forEach(btn=>{
    const star=document.createElement('span');star.className='nav-favorite-toggle';star.setAttribute('role','button');star.setAttribute('tabindex','0');star.setAttribute('aria-label','Adicionar aos favoritos');star.textContent='☆';
    btn.appendChild(star);
  });
  const favBox=document.getElementById('menuFavorites'),favItems=document.getElementById('menuFavoritesItems');
  function render(){
    nav.querySelectorAll('.nav-btn').forEach(btn=>{const v=btn.dataset.view,star=btn.querySelector('.nav-favorite-toggle');if(star){star.textContent=favorites.includes(v)?'★':'☆';star.setAttribute('aria-label',favorites.includes(v)?'Remover dos favoritos':'Adicionar aos favoritos');star.classList.toggle('is-favorite',favorites.includes(v));}});
    favItems.replaceChildren();
    favorites.forEach(v=>{const source=nav.querySelector('.nav-btn[data-view="'+CSS.escape(v)+'"]');if(!source)return;const b=document.createElement('button');b.type='button';b.className='menu-favorite-link';b.textContent=titleFor(source);b.dataset.view=v;b.addEventListener('click',()=>source.click());favItems.appendChild(b);});
    favBox.classList.toggle('hidden',favorites.length===0);
  }
  function toggleFavorite(star){const btn=star.closest('.nav-btn'),v=btn?.dataset.view;if(!v)return;favorites=favorites.includes(v)?favorites.filter(x=>x!==v):[...favorites,v].slice(-8);save();render();}
  nav.querySelectorAll('.nav-favorite-toggle').forEach(star=>{star.addEventListener('click',e=>{e.preventDefault();e.stopPropagation();toggleFavorite(star);});star.addEventListener('keydown',e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();e.stopPropagation();toggleFavorite(star);}});});
  nav.querySelectorAll('.nav-group').forEach(header=>{
    function toggle(){const expanded=header.getAttribute('aria-expanded')!=='false';header.setAttribute('aria-expanded',String(!expanded));let el=header.nextElementSibling;while(el&&!el.classList.contains('nav-group')){if(el.classList.contains('nav-btn'))el.classList.toggle('nav-collapsed',expanded);el=el.nextElementSibling;}}
    header.addEventListener('click',toggle);header.addEventListener('keydown',e=>{if(e.key==='Enter'||e.key===' '){e.preventDefault();toggle();}});
    if(header.getAttribute('aria-expanded')==='false'){let el=header.nextElementSibling;while(el&&!el.classList.contains('nav-group')){if(el.classList.contains('nav-btn'))el.classList.add('nav-collapsed');el=el.nextElementSibling;}}
  });
  render();
})();
