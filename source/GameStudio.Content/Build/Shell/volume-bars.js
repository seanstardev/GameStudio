// Pixel-aligned geometry: every visible bar has one width and one repeated pitch.
export function installVolumeBars(slider){
 const svg=slider?.querySelector('svg');
 if(!svg)throw new TypeError('A volume slider with an SVG is required.');
 const bars=[...svg.querySelectorAll('[data-level]')];
 if(!bars.length)throw new TypeError('Volume bars are required.');
 let resolution;
 function layout(){
  const style=getComputedStyle(slider);
  const width=slider.clientWidth-parseFloat(style.paddingLeft)-parseFloat(style.paddingRight);
  if(width<=0)return;
  const ratio=window.devicePixelRatio||1,available=Math.max(1,Math.floor(width*ratio));
  const count=Math.min(bars.length,Math.max(1,Math.floor((available+1)/2)));
  const bar=Math.max(1,Math.min(Math.round(2*ratio),Math.floor((available-count+1)/count)));
  const pitch=count>1?Math.max(bar+1,Math.floor((available-bar)/(count-1))):bar;
  const span=bar+(count-1)*pitch,height=Math.max(1,Math.round(18*ratio));
  svg.setAttribute('viewBox','0 0 '+span+' '+height);
  svg.style.width=span/ratio+'px';svg.style.height=height/ratio+'px';
  bars.forEach((element,index)=>{
   element.toggleAttribute('hidden',index>=count);
   element.setAttribute('x',String(index*pitch));element.setAttribute('y','0');
   element.setAttribute('width',String(bar));element.setAttribute('height',String(height));
   if(index<count)element.dataset.level=String(Math.round((index+1)/count*100));
   element.classList.toggle('filled',Number(element.dataset.level)<=Number(slider.getAttribute('aria-valuenow')));
  });
 }
 function watchResolution(){
  resolution?.removeEventListener('change',changedResolution);
  resolution=matchMedia('(resolution: '+(window.devicePixelRatio||1)+'dppx)');
  resolution.addEventListener('change',changedResolution);
 }
 function changedResolution(){layout();watchResolution();}
 const observer=new ResizeObserver(layout);observer.observe(slider);
 window.addEventListener('resize',layout);watchResolution();layout();
 window.addEventListener('pagehide',()=>{observer.disconnect();resolution?.removeEventListener('change',changedResolution);window.removeEventListener('resize',layout);},{once:true});
}
