/* LifeLink Page Intelligence — safe, read-only semantic analysis. */
(function (root) {
  'use strict';
  const MAX_SOURCE = 6000000;
  const clean = (value, limit = 1200) => String(value == null ? '' : value)
    .replace(/<script\b[\s\S]*?<\/script\s*>/gi, ' ')
    .replace(/<style\b[\s\S]*?<\/style\s*>/gi, ' ')
    .replace(/<[^>]*>/g, ' ').replace(/&nbsp;|&#160;/gi, ' ')
    .replace(/&amp;/gi, '&').replace(/&lt;/gi, '<').replace(/&gt;/gi, '>')
    .replace(/&quot;/gi, '"').replace(/&#39;|&apos;/gi, "'")
    .replace(/\s+/g, ' ').trim().slice(0, limit);
  const readAttr = (tag, name) => {
    const match = String(tag || '').match(new RegExp('\\b' + name + '\\s*=\\s*(?:"([^"]*)"|\\x27([^\\x27]*)\\x27|([^\\s>]+))', 'i'));
    return match ? clean(match[1] || match[2] || match[3] || '', 1000) : '';
  };
  const typeNames = value => {
    const raw = value && value['@type'];
    return (Array.isArray(raw) ? raw : raw ? [raw] : []).map(item => String(item).split('/').pop().split(':').pop()).filter(Boolean);
  };
  function analyse(sourceHtml, model) {
    const source = String(sourceHtml || '').slice(0, MAX_SOURCE);
    const jsonLd = [];
    const scripts = source.match(/<script\b[^>]*type\s*=\s*["']application\/ld\+json["'][^>]*>[\s\S]*?<\/script\s*>/gi) || [];
    for (const block of scripts.slice(0, 24)) {
      const body = block.replace(/^<script\b[^>]*>/i, '').replace(/<\/script\s*>$/i, '').trim();
      try { jsonLd.push(JSON.parse(body)); } catch (_) {}
    }
    const nodes = [];
    const visit = value => {
      if (!value || nodes.length >= 300) return;
      if (Array.isArray(value)) { value.slice(0, 80).forEach(visit); return; }
      if (typeof value !== 'object') return;
      if (value['@graph']) visit(value['@graph']);
      if (value['@type']) nodes.push(value);
      ['mainEntity','itemListElement','step','recipeInstructions','hasPart'].forEach(key => {
        if (value[key] && value[key] !== value) visit(value[key]);
      });
    };
    jsonLd.forEach(visit);
    const schemaTypes = Array.from(new Set(nodes.flatMap(typeNames))).slice(0, 32);
    const schema = name => nodes.find(node => typeNames(node).includes(name));
    const meta = (property, name) => {
      const tag = source.match(new RegExp('<meta\\b(?=[^>]*(?:property|name)\\s*=\\s*["\\x27]' + property + '["\\x27])[^>]*>', 'i'));
      return tag ? readAttr(tag[0], 'content').slice(0, 900) : '';
    };
    const title = clean((source.match(/<title\b[^>]*>([\s\S]*?)<\/title\s*>/i) || [])[1] || (model && model.title) || '', 180);
    const description = meta('description') || meta('og:description') || meta('twitter:description');
    const headings = [];
    for (const match of source.matchAll(/<h([1-6])\b[^>]*>([\s\S]*?)<\/h\1\s*>/gi)) {
      const value = clean(match[2], 220);
      if (value && headings.length < 100) headings.push({ level: Number(match[1]), text: value });
    }
    const listItems = [];
    for (const match of source.matchAll(/<(?:li|dd)\b[^>]*>([\s\S]*?)<\/(?:li|dd)\s*>/gi)) {
      const value = clean(match[1], 500);
      if (value && value.length > 8 && listItems.length < 160) listItems.push(value);
    }
    const imperative = /^(?:first|next|then|finally|preheat|mix|add|combine|stir|pour|place|bake|cook|chop|heat|measure|install|open|select|click|create|configure|run|build|save|review|check|test|deploy|download|upload|connect|sign in|log in|write|read|copy|paste|remove|delete|update|set|choose|ensure|verify|make|prepare|start|stop|go to|navigate|enter|type|press|tap|hold|drag|attach|submit|complete|repeat|allow|enable|disable|turn on|turn off)\b/i;
    const schemaSteps = [];
    const collectInstruction = item => {
      if (schemaSteps.length >= 80 || item == null) return;
      if (typeof item === 'string') { const value = clean(item, 500); if (value) schemaSteps.push(value); return; }
      if (Array.isArray(item)) { item.slice(0, 80).forEach(collectInstruction); return; }
      if (typeof item !== 'object') return;
      if (typeNames(item).includes('HowToSection')) { collectInstruction(item.itemListElement || item.steps); return; }
      const value = clean(item.text || item.name || item.description || '', 500);
      if (value) schemaSteps.push(value);
      if (item.itemListElement) collectInstruction(item.itemListElement);
      if (item.step && item.step !== item) collectInstruction(item.step);
    };
    const recipe = schema('Recipe'), howTo = schema('HowTo');
    if (recipe || howTo) collectInstruction((howTo || recipe).step || recipe && recipe.recipeInstructions || []);
    const actions = [];
    const addAction = (value, section, confidence) => {
      const item = clean(value, 500);
      if (!item || actions.some(existing => existing.text.toLowerCase() === item.toLowerCase()) || actions.length >= 40) return;
      actions.push({ text: item, section: clean(section, 180), confidence });
    };
    schemaSteps.forEach(value => addAction(value, 'Structured instructions', 0.98));
    listItems.forEach(value => { if (imperative.test(value)) addAction(value, 'Page instructions', 0.82); });
    const paragraphs = [];
    for (const match of source.matchAll(/<p\b[^>]*>([\s\S]*?)<\/p\s*>/gi)) {
      const value = clean(match[1], 500);
      if (value && value.length >= 24 && imperative.test(value) && paragraphs.length < 24) paragraphs.push(value);
    }
    paragraphs.forEach(value => addAction(value, 'Instruction text', 0.66));
    const article = schema('Article') || schema('NewsArticle') || schema('TechArticle') || schema('BlogPosting');
    const faq = schema('FAQPage'), product = schema('Product'), course = schema('Course');
    let pageType = 'General page', confidence = 0.42;
    if (recipe) { pageType = 'Recipe'; confidence = 0.99; }
    else if (howTo) { pageType = 'How-to guide'; confidence = 0.99; }
    else if (faq) { pageType = 'FAQ'; confidence = 0.98; }
    else if (article) { pageType = 'Article'; confidence = 0.98; }
    else if (product) { pageType = 'Product information'; confidence = 0.96; }
    else if (course) { pageType = 'Course / learning material'; confidence = 0.96; }
    else if (headings.length >= 3 && actions.length >= 3) { pageType = 'Procedural guide'; confidence = 0.78; }
    else if (headings.length >= 3) { pageType = 'Structured reference'; confidence = 0.68; }
    const facts = [];
    const addFact = (label, value) => { const item = clean(value, 260); if (item && facts.length < 18) facts.push({ label, value: item }); };
    const main = recipe || howTo || article || product || course;
    if (main) {
      addFact('Title', main.name || main.headline || main.title);
      addFact('Description', main.description);
      addFact('Author', typeof main.author === 'string' ? main.author : main.author && main.author.name);
      addFact('Published', main.datePublished); addFact('Updated', main.dateModified);
    }
    if (recipe) {
      addFact('Ingredients', Array.isArray(recipe.recipeIngredient) ? recipe.recipeIngredient.slice(0, 18).join(' · ') : '');
      addFact('Preparation time', recipe.prepTime); addFact('Cooking time', recipe.cookTime);
      addFact('Total time', recipe.totalTime); addFact('Yield', recipe.recipeYield);
    }
    if (howTo) { addFact('Estimated time', howTo.totalTime); addFact('Supplies', Array.isArray(howTo.supply) ? howTo.supply.map(x => typeof x === 'string' ? x : x.name).join(' · ') : ''); }
    if (product) { addFact('Brand', typeof product.brand === 'string' ? product.brand : product.brand && product.brand.name); addFact('Category', product.category); }
    if (course) addFact('Provider', typeof course.provider === 'string' ? course.provider : course.provider && course.provider.name);
    const firstParagraph = (source.match(/<p\b[^>]*>([\s\S]*?)<\/p\s*>/i) || [])[1];
    const summary = description || clean(firstParagraph, 900) || (model && model.text ? clean(model.text, 900) : '');
    const plain = clean(source, 20000);
    return {
      version: 1, pageType, confidence, title: title || String(model && model.title || ''),
      summary, headings, outline: headings.slice(0, 60), schemaTypes, facts, actions,
      actionCount: actions.length, wordCount: plain ? plain.split(/\s+/).length : 0,
      listItemCount: listItems.length, structuredDataCount: nodes.length,
      limitations: ['Read-only analysis of the captured page. Site code is not executed and protected frames, passwords, private account data and hidden application state are not accessed.']
    };
  }
  function mountCard() {
    try {
      if (!root.document || !root.activeLPEModel || root.activeLPEModel.strategy !== 'native') return;
      const host = root.document.querySelector('#lpe-native-view .lpe-native-article');
      if (!host) return;
      const old = host.querySelector('.lpe-intelligence-card'); if (old) old.remove();
      const data = root.activeLPEModel.intelligence || analyse('', root.activeLPEModel);
      root.activeLPEModel.intelligence = data;
      const card = root.document.createElement('section'); card.className = 'lpe-intelligence-card';
      const header = root.document.createElement('div'); header.className = 'lpe-intelligence-header';
      const heading = root.document.createElement('div'), name = root.document.createElement('b');
      name.textContent = 'LifeLink page understanding'; heading.appendChild(name);
      const meta = root.document.createElement('span'); meta.className = 'lpe-intelligence-meta';
      meta.textContent = data.pageType + ' · ' + Math.round(data.confidence * 100) + '% confidence · ' + data.wordCount.toLocaleString() + ' words';
      heading.appendChild(meta); header.appendChild(heading); card.appendChild(header);
      if (data.summary) { const p = root.document.createElement('p'); p.className = 'lpe-intelligence-summary'; p.textContent = data.summary; card.appendChild(p); }
      if (data.facts.length) {
        const facts = root.document.createElement('div'); facts.className = 'lpe-intelligence-facts';
        data.facts.slice(0, 8).forEach(fact => {
          const item = root.document.createElement('div'), label = root.document.createElement('b'), value = root.document.createElement('span');
          label.textContent = fact.label; value.textContent = fact.value; item.append(label, value); facts.appendChild(item);
        });
        card.appendChild(facts);
      }
      if (data.actions.length) {
        const details = root.document.createElement('details'); details.className = 'lpe-intelligence-actions';
        const summary = root.document.createElement('summary'); summary.textContent = 'Actionable steps found · ' + data.actions.length; details.appendChild(summary);
        const list = root.document.createElement('ol');
        data.actions.slice(0, 20).forEach(action => { const li = root.document.createElement('li'); li.textContent = action.text; list.appendChild(li); });
        details.appendChild(list); card.appendChild(details);
      }
      const currentPage = typeof root.lpeCurrentPage === 'function' ? root.lpeCurrentPage() : null;
      if (currentPage && Array.isArray(currentPage.steps) && currentPage.steps.length) {
        const checklist = root.document.createElement('details'); checklist.className = 'lpe-intelligence-checklist'; checklist.open = true;
        const done = currentPage.steps.filter(step => step.checked).length;
        const summary = root.document.createElement('summary'); summary.textContent = 'LifeLink checklist · ' + done + '/' + currentPage.steps.length + ' complete'; checklist.appendChild(summary);
        const list = root.document.createElement('div'); list.className = 'lpe-intelligence-checklist-items';
        currentPage.steps.forEach(step => {
          const label = root.document.createElement('label'); label.className = 'lpe-intelligence-checklist-item';
          const input = root.document.createElement('input'); input.type = 'checkbox'; input.checked = !!step.checked;
          input.dataset.a = 'lpeSemanticStepToggle'; input.dataset.i = String(step.id);
          const text = root.document.createElement('span'); text.textContent = step.text;
          if (step.checked) text.className = 'is-complete';
          label.append(input, text); list.appendChild(label);
        });
        checklist.appendChild(list); card.appendChild(checklist);
      }
      if (data.outline.length) {
        const details = root.document.createElement('details'); details.className = 'lpe-intelligence-outline';
        const summary = root.document.createElement('summary'); summary.textContent = 'Page structure · ' + data.outline.length + ' headings'; details.appendChild(summary);
        const list = root.document.createElement('ul');
        data.outline.slice(0, 24).forEach(item => { const li = root.document.createElement('li'); li.style.marginLeft = Math.max(0, item.level - 1) * 8 + 'px'; li.textContent = item.text; list.appendChild(li); });
        details.appendChild(list); card.appendChild(details);
      }
      if (data.schemaTypes.length) { const types = root.document.createElement('p'); types.className = 'lpe-intelligence-meta'; types.textContent = 'Structured data: ' + data.schemaTypes.slice(0, 10).join(' · '); card.appendChild(types); }
      const buttons = root.document.createElement('div'); buttons.className = 'lpe-intelligence-buttons';
      if (data.actions.length && typeof root.lpeSavePageProgress === 'function') {
        const make = root.document.createElement('button'); make.type = 'button'; make.className = 'btn pri'; make.textContent = 'Create LifeLink checklist';
        make.addEventListener('click', () => root.lpeSavePageProgress(data.title || root.activeLPEModel.title, data.actions.slice(0, 40)));
        buttons.appendChild(make);
      }
      if (typeof root.sendMsg === 'function') {
        const ask = root.document.createElement('button'); ask.type = 'button'; ask.className = 'btn'; ask.textContent = 'Ask AI about this page';
        ask.addEventListener('click', () => root.sendMsg('Analyse the currently open page. Explain its purpose, key sections, important facts, and practical next steps. Do not assume suggested actions have been completed.'));
        buttons.appendChild(ask);
      }
      if (buttons.childNodes.length) card.appendChild(buttons);
      host.appendChild(card);
    } catch (error) { if (root.console && root.console.warn) root.console.warn('LifeLink page intelligence could not render.', error); }
  }
  root.LifeLinkPageIntelligence = { analyse, mountCard };
  if (typeof root.lpeBuildPageModel === 'function' && !root.__lifeLinkPageIntelligenceWrapped) {
    const originalBuild = root.lpeBuildPageModel;
    root.lpeBuildPageModel = function () {
      const args = arguments, model = originalBuild.apply(this, args);
      if (model) model.intelligence = analyse(args[0], model);
      return model;
    };
    const originalRender = root.lpeRenderNativeView;
    if (typeof originalRender === 'function') root.lpeRenderNativeView = function () {
      const result = originalRender.apply(this, arguments); mountCard(); return result;
    };
    root.__lifeLinkPageIntelligenceWrapped = true;
  }
})(typeof window !== 'undefined' ? window : globalThis);
