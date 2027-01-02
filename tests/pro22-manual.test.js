// Pass the Windows default export, then optionally the --dump-default-profiles orca+codex export.
// --refresh rebuilds the embedded offline table.
'use strict';
const fs = require('node:fs'), path = require('node:path'), vm = require('node:vm'), assert = require('node:assert/strict');
const dir = path.resolve(__dirname,'../docs/cxt12e4-manual');
const html = fs.readFileSync(path.join(dir,'index.html'),'utf8');
const reference=JSON.parse(fs.readFileSync(path.join(dir,'../../install/windows-home/22E4-Pro.reference.json'),'utf8'));
const file = path.join(dir,'22e4.html');
const oldLayers = JSON.parse(vm.runInNewContext('JSON.stringify('+html.match(/const layers = (\[[\s\S]*?\n    \]);/)[1]+')'));
const expected = oldLayers.sort((a,b)=>a.n-b.n).map(({n,name,keys,enc})=>({
  n, name:({1:'Codex',2:'终端 / tmux',5:'Blender',6:'Total Commander',8:'通用 / 浏览器'})[n] || name,
  keys:n===1?[]:keys.map(k=>k.map(t=>t.replace(' / K12组合','').replace('；组合切任务栏','').replace('；长按切 tmux session 01',''))), enc
}));
let page=fs.readFileSync(file,'utf8');
if(process.argv.includes('--refresh')){
  page=page.replace(/^const profiles = .*;$/m,()=> 'const profiles = '+JSON.stringify(expected)+';');
  fs.writeFileSync(file,page);
}
assert.match(html,/href="22e4.html"/);
assert.match(fs.readFileSync(path.join(dir,'shortcuts.html'),'utf8'),/href="22e4.html"/);
assert(!page.includes('K12组合'));
const js=page.match(/<script>([\s\S]+?)<\/script>/)[1];
new vm.Script(js);
const {profiles,keys,legacy} = JSON.parse(vm.runInNewContext(js.split('function led(')[0] +
  'JSON.stringify({profiles,keys:profiles.map(p=>[false,true].map(num=>caps.slice(1).map((_,i)=>keyInfo(i+1,p,num)))),legacy})',
  {URLSearchParams,location:{search:'?source=tmux'}}));
assert.deepEqual(profiles,expected);
assert.deepEqual(legacy.filter(Boolean),[4,8,1,2,3,5,6,7,9,10,11,12]);
const [target,dualTarget]=process.argv.slice(2).filter(arg=>arg!=='--refresh');
assert(target && !target.startsWith('-'),'Supply the fresh Windows --dump-default-profiles export as first argument.');
const exported=JSON.parse(fs.readFileSync(target,'utf8').replace(/^\ufeff/,''));
assert.match(page, /id="windows-settings"[\s\S]+?分层按键设置[\s\S]+?<strong>22E4 Pro<\/strong>[\s\S]+?<strong>12E4 Pro<\/strong>[\s\S]+?<strong>12E4<\/strong>[\s\S]+?<strong>Xbox<\/strong>/);
assert(page.includes('19 个短按键和 4 个旋钮') && page.includes('4K 主屏') && page.includes('本层恢复默认'));
assert.equal(exported.length,8);
for (const {devices} of exported) {
  assert.deepEqual(devices.map(d=>[d.device,d.controls.length]),[['pro22',31],['pro12',24],['keyboard',24],['xbox',26]]);
  const map=devices[0].controls;
  assert.deepEqual(map.filter(c=>c.control.startsWith('left.')).map(c=>c.control),['left.1','left.2','left.3','left.4','left.5','left.6','left.7']);
  assert.deepEqual(map.filter(c=>c.control.startsWith('button.')).map(c=>c.label.split(' ')[0]),[...'789＊456／1230']);
  assert(map.every(c=>c.control===c.action));
}
const sessions=[0,1,5,6,10,11,15,16],digits=[17,18,19,12,13,14,7,8,9];
assert.equal(vm.runInNewContext(js.split('function led(')[0]+'layer.name',
  {URLSearchParams,location:{search:''}}),'Orca 对话');
assert(page.includes('?source=tmux&amp;layer=1') && page.includes('连续 40 分钟无键鼠输入时全部熄灯'));
const orcaPalette=vm.runInNewContext(js.split('function led(')[0]+'palette',
  {URLSearchParams,location:{search:'?source=orca'}});
assert.equal(orcaPalette['无任务或会话'],'#ffffff');
assert.equal(orcaPalette['已查看或空闲'],orcaPalette['无任务或会话']);
const orca=reference.orca;
assert.deepEqual(orca.digits,[...'1234567890']);
assert.equal(orca.doubleTapMs,350);
const tabPalette=vm.runInNewContext(js.split('function led(')[0]+'tabPalette',
  {URLSearchParams,location:{search:'?source=orca&layer=2'}});
assert.equal(tabPalette['当前标签'],'#00ffff');
assert.equal(tabPalette['其他标签'],'#ffffff');
assert.equal(tabPalette['空位熄灯'],'#151c24');
assert.deepEqual(orca.layers[2].digitLights,{active:'青色',other:'白色',empty:'熄灭'});
assert.match(page,/id="orcaNav"[\s\S]+?转动选行，再按确认，Esc 取消[\s\S]+?跳转到…/);
const scroll=orca.sharedL1L2.K4Scroll;
const chatNote=page.match(/<div id="orcaChatArea" hidden>([\s\S]+?)<\/div>/)[1];
assert.deepEqual(scroll,{target:'singleVisibleConversation',viewportPercentPerDetent:2,
  fastTurnMultipliers:[1,2,4,7,10],resetAfterMs:180,resetOnReverse:true,resetOnPress:true});
assert(chatNote.includes(scroll.fastTurnMultipliers.join('、')+' 倍'));
assert(chatNote.includes(scroll.resetAfterMs+' 毫秒'));
for(const manual of [chatNote,html]) assert(manual.includes('可见高度的 '+scroll.viewportPercentPerDetent+'%'));
assert.deepEqual(reference.encoderOrder,['counterclockwise','clockwise','press']);
for (const layer of [1,2,3,4,5,6,7,8]) {
  const {keys:[orcaKeys,orcaNum],enc} = JSON.parse(vm.runInNewContext(js.split('function led(')[0] +
    'JSON.stringify({keys:[false,true].map(num=>caps.slice(1).map((_,i)=>keyInfo(i+1,layer,num))),enc:layer.enc})',
    {URLSearchParams,location:{search:'?source=orca&layer='+layer}}));
  assert.doesNotMatch(JSON.stringify(orcaKeys), /tmux|Codex/);
  assert.deepEqual([orcaKeys[5].name,orcaKeys[6].name],
    layer===1?['新建对话','拆分标签页']:layer===2?['对话顶部','对话底部']:['End','向下翻页']);
  assert.deepEqual([orcaNum[5].name,orcaNum[6].name],['=','Tab']);
  assert.deepEqual([10,11,15].map(i=>orcaKeys[i].name),
    layer<=2?['左侧标签','右侧标签',layer===1?'对话列表':'模型菜单']:['Home','向上翻页','上个窗口']);
  assert.deepEqual([10,11,15].map(i=>orcaNum[i].name),['(',')','退格']);
  sessions.forEach((ix,q)=>{
    if(q===7) assert.equal(orcaKeys[ix].hold,'');
    else assert(orcaKeys[ix].hold.endsWith('Bot 0'+(q+1)));
    assert.equal(orcaNum[ix].hold,orcaKeys[ix].hold);
    assert.equal(orcaKeys[ix].badge,'Bot 0'+(q+1));
    assert(orcaKeys[ix].lamp);
  });
  [...digits,20].forEach((ix,q)=>{
    if(layer===1) {
      assert.equal(orcaKeys[ix].name,'Orca 对话 '+(q+1));
      assert(orcaKeys[ix].info.includes(orca.doubleTapMs+' 毫秒内双击'));
    } else if(layer===2) {
      assert.equal(orcaKeys[ix].name,'标签 '+(q+1));
      assert(orcaKeys[ix].info.includes('第 '+(q+1)+' 个可见标签'));
      assert(!orcaKeys[ix].info.includes('双击'));
      assert.equal(orcaKeys[ix].lamp,q>=6?'空位熄灯':q===2?'当前标签':'其他标签');
    } else assert.equal(orcaKeys[ix].name,keys[layer-1][0][ix].name);
    assert(orcaKeys[ix].hold.endsWith('Orca '+String(q+1).padStart(2,'0')));
    assert.equal(orcaNum[ix].hold,'');
    assert.equal(orcaNum[ix].name,'输入 '+orca.digits[q]);
    assert.equal(orcaNum[ix].lamp,orcaKeys[ix].lamp);
  });
  if(layer<=2) {
    const mapping=orca.layers[layer];
    assert.deepEqual([orcaKeys[3].name,orcaKeys[4].name],['切换侧边栏','切换右侧边栏']);
    assert.deepEqual([orcaKeys[3].name,orcaKeys[4].name],[orca.sharedL1L2['*'],orca.sharedL1L2['/']]);
    // The HTML table puts Press between directions. The hardware reference puts it last.
    assert.deepEqual(enc.map(([,ccw,press,cw])=>[ccw,cw,press]),
      [mapping.K1,mapping.K2,orca.sharedL1L2.K3,orca.sharedL1L2.K4]);
    assert.deepEqual(sessions.slice(0,-1).map(ix=>orcaKeys[ix].name),
      ['PRT','SCR','END','PGD','HOM','PGU','ALT'].map(key=>mapping.shortPress[key]));
    assert.match(orcaKeys[10].info,/左侧相邻/);
    assert.match(orcaKeys[11].info,/右侧相邻/);
    if(layer===1) {
      assert.match(orcaKeys[5].info,/FN \+ 0/);
      assert.match(orcaKeys[15].info,/对话编号/);
      assert.match(page,/id="orcaNote"[^>]*>[^<]*ALT 查看对话编号/);
      assert.match(orcaKeys[6].info,/向右.*向下/);
    } else {
      assert.equal(orcaKeys[1].name,'PixPin 贴图');
      assert.deepEqual(mapping.K1,['左侧标签','右侧标签','标签列表']);
      assert.deepEqual(mapping.K2,['返回','前进','全局搜索']);
    }
  }
  if(layer!==2) assert.equal(new Set([...sessions,...digits,20].map(i=>orcaKeys[i].badge)).size,18);
  const toggle=layer<=2?'FN + ＊ '+orca.sharedL1L2['FN+*']:'';
  assert.equal(orcaKeys[3].chord,toggle);
  assert.equal(orcaNum[3].chord,'');
  assert.equal(orcaKeys[4].chord,'FN + ／ 打开 Bot 08');
  assert.equal(orcaKeys[16].chord,(toggle?toggle+'。':'')+orcaKeys[4].chord);
  assert.equal(orcaNum[16].chord,'');
  assert.equal(orcaKeys[20].badge,layer===2?'空位熄灯':'Orca 10');
  assert.equal(orcaKeys[20].chord,layer<=2?'FN + 0 '+orca.sharedL1L2['FN+0']:'');
}
// Dual mode keeps the original Orca actions except for the switch chord
// and the standalone Codex layer. Compare all 22 positions and both modes.
const dual=reference['orca+codex'];
assert.equal(reference.defaultSessionSource,'tmux');
assert.equal(dual.sessionSource,'orca+codex');
assert(page.includes('?source=orca%2Bcodex&amp;layer=2'));
function preview(source,n) {
  return JSON.parse(vm.runInNewContext(js.split('function led(')[0]+
    'JSON.stringify({name:layer.name,enc:layer.enc,keys:[false,true].map(num=>caps.slice(1).map((_,i)=>keyInfo(i+1,layer,num)))})',
    {URLSearchParams,location:{search:'?source='+encodeURIComponent(source)+'&layer='+n}}));
}
for(let n=1;n<=8;n++) {
  const mix=preview(dual.sessionSource,n), base=preview('orca',n);
  const [work,num]=mix.keys;
  const toggle='FN + ＊ '+dual.sharedL1L2['FN+*'];
  if(n<=2){
    assert.equal(work[3].chord,toggle);
    assert.equal(work[4].chord,'FN + ／ '+dual.sharedL1L2['FN+/']);
    assert.equal(work[16].chord,toggle+'。'+work[4].chord);
    for(const i of [3,4,16]) assert.equal(num[i].chord,'');
  }
  if(n!==2){
    if(n===1) for(const i of [3,16]) base.keys[0][i].chord=work[i].chord;
    assert.deepEqual(mix,base);
    continue;
  }
  assert.equal(mix.name,'Codex');
  assert.deepEqual(mix.enc,expected[0].enc);
  const short=dual.layers[2].shortPress;
  assert.deepEqual(sessions.slice(0,-1).map(ix=>work[ix].name),
    ['PRT','SCR','END','PGD','HOM','PGU','ALT'].map(key=>short[key]));
  assert.deepEqual([5,6,10,11,15].map(i=>work[i].name),
    ['聚焦输入框','侧边聊天','历史后退','历史前进','Codex 任务列表']);
  assert.match(work[10].info,/访问记录.*后退/);
  assert.match(work[11].info,/访问记录.*前进/);
  assert.deepEqual([mix.enc[1][1],mix.enc[1][3]],['上一个相邻任务','下一个相邻任务']);
  for (const i of sessions) {
    assert.equal(work[i].hold,base.keys[0][i].hold);
    assert.equal(work[i].lamp,base.keys[0][i].lamp);
  }
  assert.deepEqual(num,preview('orca',1).keys[1].map((item,i)=>({
    ...item, badge:work[i].badge, lamp:i===2?'数字模式':work[i].lamp
  })));
  assert.deepEqual([3,4,20].map(i=>work[i].name),[short['*'],short['/'],short['0']]);
  assert.equal(work[20].hold,'');
  assert.equal(work[20].chord,'');
  assert.equal(work[20].lamp,'定位白灯');
  digits.forEach((i,q)=>{
    assert.equal(work[i].name,'任务 '+(q+1));
    assert.match(work[i].info,/双击聚焦/);
    assert.equal(work[i].hold,'长按 650 毫秒打开并聚焦 Codex 任务 '+(q+1));
    assert.equal(work[i].chord,'FN + '+(q+1)+' 切到任务栏第 '+(q+1)+' 位');
    assert.equal(work[i].lamp,keys[0][0][i].lamp);
  });
}
if(dualTarget) {
  const mixed=JSON.parse(fs.readFileSync(dualTarget,'utf8').replace(/^\ufeff/,''));
  const l2=mixed.find(p=>p.layer===2), view=preview(dual.sessionSource,2);
  assert.equal(l2.name,'L2 · '+view.name);
  const controls=l2.devices.find(d=>d.device==='pro22').controls;
  const codex=exported.find(p=>p.layer===1).devices;
  const defaults=codex.find(d=>d.device==='pro22').controls;
  for (const id of ['pro12','keyboard','xbox']) {
    assert.deepEqual(l2.devices.find(d=>d.device===id),codex.find(d=>d.device===id),id+' dual L2 vs Codex L1');
  }
  const encoders=table=>table.filter(c=>c.control.startsWith('encoder.'));
  assert.deepEqual(encoders(controls),encoders(defaults));
  const keyNames=vm.runInNewContext(js.split('function led(')[0]+'caps',
    {URLSearchParams,location:{search:'?source=orca%2Bcodex&layer=2'}});
  const buttons=controls.filter(c=>!c.control.startsWith('encoder.'));
  assert.equal(buttons.length,19);
  for (const {control,action,label,title} of buttons) {
    const cap=label.split(' · ')[0], index=keyNames.indexOf(cap);
    assert(index>0);
    assert.equal(action,control);
    assert.equal(title,cap+' · '+view.keys[0][index-1].name);
  }
  console.log('PASS: dual-mode 22E4 L2 preview matches all 19 short taps and 12 Codex dial actions.');
}
for (const [l,[work,num]] of keys.entries()){
  const layout=exported.find(x=>x.layer===l+1).devices.find(x=>x.device==='keyboard');
  assert.equal(layout.controls.length,24);
  for(const [i,old] of legacy.entries()) if(old && l!==0){
    const action=layout.controls.find(c=>c.control==='button.'+old);
    assert.equal(action.action,'button.'+old);
    assert.equal(work[i-1].name,expected[l].keys[old-1][0]);
  }
  for(const mode of [work,num]){
    assert.equal(mode.length,22);assert.equal(mode[21].name,'回车');
    sessions.forEach((ix,q)=>assert(mode[ix].hold.endsWith('tmux 0'+(q+1))));
    assert.equal(mode.filter(k=>k.badge.startsWith('tmux')).length,8);
  }
  for(let i=0;i<9;i++){
    assert.equal(num[digits[i]].name,'输入 '+(i+1));
    assert.equal(work[digits[i]].lamp,num[digits[i]].lamp);
    assert(work[digits[i]].hold.endsWith('任务 '+(i+1)));
    assert.equal(num[digits[i]].hold,'');
    if(l===0)assert.equal(work[digits[i]].name,'任务 '+(i+1));
  }
  assert.deepEqual(sessions.map(x=>num[x].name),['+','-','=','Tab','(',')','退格','.']);
  assert.equal(work[0].name,'PixPin 截图');
  assert.equal(work[1].name,l===0?'直接粘贴':'PixPin 贴图');
  if(l===0){
    assert.match(work[0].info,/Ctrl \+ Alt \+ C/);
    assert.match(work[1].info,/Ctrl \+ V/);
    assert(!work[1].info.includes('Alt'));
  }
  assert.equal(num[2].lamp,'数字模式');
  assert.equal(work[2].lamp,'工作模式');
  assert.match(js, /palette\[state\]\|\|'#ffffff'/);
  assert.match(js, /工作模式:'#ffffff',数字模式:'#b55bff'/);
}
assert.deepEqual(reference.codexShortPress,{PRT:'Ctrl+Alt+C', SCR:'Ctrl+V', END:'forkThread', PGD:'openSideChat', HOM:'https://chatgpt.com/', PGU:'stepWorkspaceLayout', ALT:'toggleSidebar'});
assert.deepEqual(reference.codexShortcuts,{previousThread:'Ctrl+Alt+[', nextThread:'Ctrl+Alt+]', openSideChat:'Ctrl+Alt+S', stepWorkspaceLayout:'Ctrl+Shift+B', toggleSidebar:'Ctrl+Shift+S'});
for (const [index,[work,num]] of keys.entries()){
  assert.deepEqual([5,6,10].map(i=>work[i].name),index===0?['分叉任务','侧边聊天','右栏 ChatGPT']:['End','向下翻页','Home']);
  assert.deepEqual([5,6,10].map(i=>num[i].name),['=','Tab','(']);
  assert.equal(work[11].name, index===0?'右分栏':'向上翻页');
  assert.equal(work[15].name, index===0?'左侧栏':'上个窗口');
  assert.equal(num[15].name,'退格');
  assert.equal(num[11].name,')');
  if(index===0){
    assert.match(work[11].info,/Ctrl \+ Shift \+ B/);
    assert.match(work[15].info,/Ctrl \+ Shift \+ S/);
    assert.equal(work[11].name,work[4].name);
    assert.equal(work[15].name,work[3].name);
    for (const i of [3,4,20]) assert.equal(work[i].chord,'');
    assert.match(work[6].info,/Ctrl \+ Alt \+ S/);
    assert.deepEqual([11,15,16].map(i=>work[i].name),['右分栏','左侧栏','组合键']);
  }
}
assert.deepEqual(reference.codexCompletion,{finishAsyncOnSuccess:true, unread:'green', viewed:'white'});
assert(page.includes('未回复的异步提问卡') && page.includes('完成未读也会亮绿') && page.includes('成功打开后转白'));
assert.equal(reference.codexK1Ultra.default,'manual');
for (const value of [reference.codexK1Ultra.localPreferenceFile,reference.codexK1Ultra.optInValue,'使用完整访问权限']) {
  assert(page.includes(value));
  assert(fs.readFileSync(path.join(dir,'../../install/windows-home/22E4-Pro.md'),'utf8').includes(value));
}
assert.deepEqual(reference.browserScroll, {layer:8,encoder:4,target:'pageUnderPointer',dia:'nativeWheelOverSameWindow',
  modifiers:[],clockwise:'down',counterclockwise:'up',press:'refresh'});
assert(page.includes('Windows 原生滚轮') && page.includes('Dia') && page.includes('旋转 K4 滚动') && page.includes('按下 K3 恢复 100%'));
assert.deepEqual(reference.encoders[3], ['JS_21','JS_22','RightCtrl+F23']);
for(const value of ['JS_21','JS_22','右 Ctrl + F23']){
  assert(page.includes(value));
  assert(fs.readFileSync(path.join(dir,'../../install/windows-home/22E4-Pro.md'),'utf8').includes(value));
}
const recovery=reference.hubRecovery;
assert.equal(recovery.default,false);
assert.equal(recovery.consecutiveRefusals,2);
assert.equal(recovery.timeoutSeconds,180);
for(const value of [recovery.enableSwitch,recovery.localPreferenceFile]){
  assert(page.includes(value));
  assert(fs.readFileSync(path.join(dir,'../../install/windows-home/22E4-Pro.md'),'utf8').includes(value));
}
const pulse=reference.lighting.layerPulse;
assert.equal(pulse.slot,6);
assert.equal(pulse.intervalMs,1500);
assert.equal(pulse.durationMs,220);
assert.equal(pulse.gapMs,120);
assert.equal(pulse.flashes,2);
const palette=JSON.parse(vm.runInNewContext('JSON.stringify('+js.match(/^const layerColors = (.+);$/m)[1]+')'));
assert.deepEqual(palette.slice(1),pulse.colors);
assert.deepEqual(pulse.colors,['#C000C8','#FF1464','#FF6000','#8000FF','#FFDC00','#00C8FF','#00FF00','#7088B8']);
assert(page.includes('var(--pulse)') && page.includes('22.6667%'));
assert(page.includes(pulse.name) && page.includes('layer-pulse'));
console.log('PASS: 22E4 Pro, 8 Windows profiles, 3 sources, 1056 key previews, 4 encoders/layer, mode and hold semantics.');
