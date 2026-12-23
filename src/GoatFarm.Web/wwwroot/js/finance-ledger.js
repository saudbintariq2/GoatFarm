(() => {
  const monthEl = document.getElementById('finMonth');
  const reload = () => {
    const tab = document.querySelector('#finance-tabs .tab.active')?.dataset.fintab || 'overview';
    const url = new URL(location.href);
    if (monthEl?.value) url.searchParams.set('month', monthEl.value);
    url.searchParams.set('tab', tab);
    location.href = url.pathname + url.search;
  };

  const post = async (url, body, method = 'POST', flags = {}) => {
    const confirmDuplicate = !!flags.confirmDuplicate;
    const payload = body && confirmDuplicate ? { ...body, confirmPossibleDuplicate: true } : body;
    const res = await fetch(url, {
      method,
      headers: { 'Content-Type': 'application/json', 'Accept': 'application/json' },
      body: payload == null ? undefined : JSON.stringify(payload)
    });
    if (res.status === 202) { farmNotify('Submitted for approval.', 'success'); return null; }
    if (!res.ok) {
      const err = await res.json().catch(() => ({}));
      if (res.status === 409 && err.requiresOverdraftConfirmation && body && !flags.confirmOverdraft) {
        const reason = prompt(err.error + '\n\nReason for paying below zero:');
        if (!reason?.trim()) throw new Error(err.error);
        return post(url, { ...body, confirmOverdraft: true, overdraftReason: reason.trim() }, method, { ...flags, confirmOverdraft: true });
      }
      if (res.status === 409 && err.requiresConfirmation && body && !confirmDuplicate) {
        const ask = window.GoatRecords?.showConfirm;
        const ok = ask
          ? await ask(err.error + '\n\nSave anyway?')
          : confirm(err.error + '\n\nSave anyway?');
        if (ok) return post(url, body, method, { ...flags, confirmDuplicate: true });
        throw new Error(err.error);
      }
      throw new Error(err.error || 'Could not save that.');
    }
    return res.json().catch(() => ({}));
  };

  const ymd = d => {
    const z = n => String(n).padStart(2, '0');
    return d.getFullYear() + '-' + z(d.getMonth() + 1) + '-' + z(d.getDate());
  };

  const rs = n => 'Rs ' + Math.round(+n || 0).toLocaleString('en-US');

  const finRoot = document.getElementById('view-finance');
  const closedMonths = new Set((finRoot?.dataset.closedMonths || '').split(',').map(s => s.trim()).filter(Boolean));
  const financeMonth = finRoot?.dataset.financeMonth || '';
  const monthLocked = dateStr => {
    const key = dateStr && dateStr.length >= 7 ? dateStr.slice(0, 7) : financeMonth;
    return closedMonths.has(key);
  };

  const reloadTabs = new Set(['bank', 'salesar', 'budget', 'profitshare', 'tx', 'capexopex', 'capital']);

  document.querySelectorAll('#finance-tabs [data-fintab]').forEach(btn => {
    btn.addEventListener('click', () => {
      const name = btn.dataset.fintab;
      const url = new URL(location.href);
      if (monthEl?.value) url.searchParams.set('month', monthEl.value);
      url.searchParams.set('tab', name);
      const finRoot = document.getElementById('view-finance');
      if (reloadTabs.has(name) && finRoot?.dataset.ledgerLoaded !== 'true') {
        location.href = url.pathname + url.search;
        return;
      }
      document.querySelectorAll('#finance-tabs .tab').forEach(t => t.classList.toggle('active', t.dataset.fintab === name));
      document.querySelectorAll('#view-finance .finview').forEach(p => {
        p.style.display = p.id === 'fin-' + name ? '' : 'none';
      });
      history.replaceState(null, '', url);
    });
  });

  document.getElementById('ar-payment-status')?.addEventListener('change', () => {
    const paid = document.getElementById('ar-payment-status').value === 'paid';
    document.getElementById('ar-account-wrap').style.display = paid ? '' : 'none';
  });

  document.getElementById('ar-customer')?.addEventListener('change', async () => {
    const sel = document.getElementById('ar-customer');
    if (sel.value !== '__add') return;
    const name = prompt('Customer name');
    sel.value = '';
    if (!name?.trim()) return;
    try {
      await post('/Finance/SaveBusinessCustomer', { name: name.trim() });
      reload();
    } catch (e) { farmNotify(e.message); }
  });

  const chooseAccount = () => {
    const opts = [...document.querySelectorAll('#bank-tx-account option')].filter(o => o.value);
    if (!opts.length) { farmNotify('Add a Cash or Bank account first.'); return 0; }
    const n = +prompt('Choose account:\n' + opts.map((o, i) => (i + 1) + '. ' + o.textContent).join('\n'), '1');
    if (!(n >= 1 && n <= opts.length)) return 0;
    return +opts[n - 1].value;
  };

  document.getElementById('addCustomerInvoice')?.addEventListener('click', async () => {
    const customerId = +document.getElementById('ar-customer').value || 0;
    const amount = +document.getElementById('ar-amount').value || 0;
    const date = document.getElementById('ar-date').value;
    if (!customerId) { farmNotify('Choose a customer.'); return; }
    if (!amount || !date) { farmNotify('Enter the invoice date and total.'); return; }
    const paid = document.getElementById('ar-payment-status').value === 'paid';
    const accountId = +document.getElementById('ar-account').value || 0;
    if (paid && !accountId) { farmNotify('Choose the Cash/Bank account that received the money.'); return; }
    const type = document.getElementById('ar-type').value;
    const note = document.getElementById('ar-note').value.trim();
    try {
      await post('/Finance/SaveCustomerInvoice', {
        customerId,
        date,
        dueDate: document.getElementById('ar-due').value || null,
        description: note ? type + ' — ' + note : type,
        amount,
        paidAmount: paid ? amount : 0,
        accountId: paid ? accountId : null
      });
      reload();
    } catch (e) { farmNotify(e.message); }
  });

  document.getElementById('addPayable')?.addEventListener('click', async () => {
    const supplierName = document.getElementById('ap-supplier').value.trim();
    const amount = +document.getElementById('ap-amount').value || 0;
    const date = document.getElementById('ap-date').value;
    const type = document.getElementById('ap-type').value;
    const note = document.getElementById('ap-note').value.trim();
    const paid = +document.getElementById('ap-paid-now').value || 0;
    const accountId = +document.getElementById('ap-account').value || 0;
    if (!supplierName || !amount || !date) { farmNotify('Enter the supplier, date and amount.'); return; }
    if (paid > 0 && !accountId && !document.getElementById('ap-post-expense').checked) {
      farmNotify('Choose the account the payment came from.');
      return;
    }
    try {
      const postExpense = document.getElementById('ap-post-expense').checked;
      await post('/Finance/SaveSupplierPayable', {
        supplierName,
        date,
        dueDate: document.getElementById('ap-due').value || null,
        description: note ? type + ' — ' + note : type,
        amount,
        paidAmount: paid,
        accountId: accountId || null,
        postToExpense: postExpense,
        expenseType: type
      });
      reload();
    } catch (e) { farmNotify(e.message); }
  });

  document.getElementById('addLoan')?.addEventListener('click', async () => {
    const name = document.getElementById('ln-name').value.trim();
    const amount = +document.getElementById('ln-amt').value || 0;
    const note = document.getElementById('ln-note').value.trim();
    if (!name || !amount) { farmNotify('Enter who the money is owed to, and the amount.'); return; }
    try {
      await post('/Finance/SaveSupplierPayable', {
        supplierName: name,
        date: new Date().toISOString().slice(0, 10),
        description: note ? 'Loan — ' + note : 'Loan',
        amount,
        paidAmount: 0
      });
      reload();
    } catch (e) { farmNotify(e.message); }
  });

  document.querySelectorAll('[data-receive-invoice]').forEach(btn => {
    btn.addEventListener('click', async () => {
      const due = +btn.dataset.due || 0;
      const amount = +prompt('Outstanding ' + rs(due) + '. Amount received:', String(due));
      if (!(amount > 0)) return;
      const accountId = chooseAccount();
      if (!accountId) return;
      try {
        await post('/Finance/ReceiveInvoice', { id: +btn.dataset.receiveInvoice, amount, accountId, date: ymd(new Date()) });
        reload();
      } catch (e) { farmNotify(e.message); }
    });
  });

  document.querySelectorAll('[data-pay-ap]').forEach(btn => {
    btn.addEventListener('click', async () => {
      const due = +btn.dataset.due || 0;
      const amount = +prompt('Outstanding ' + rs(due) + '. Amount paid:', String(due));
      if (!(amount > 0)) return;
      const accountId = chooseAccount();
      if (!accountId) return;
      try {
        await post('/Finance/PayPayable', { id: +btn.dataset.payAp, amount, accountId, date: ymd(new Date()) });
        reload();
      } catch (e) { farmNotify(e.message); }
    });
  });

  document.querySelectorAll('[data-del-invoice]').forEach(btn => {
    btn.addEventListener('click', async () => {
      if (!confirm('Delete this invoice?')) return;
      try { await post('/Finance/DeleteInvoice?id=' + btn.dataset.delInvoice, null, 'DELETE'); reload(); }
      catch (e) { farmNotify(e.message); }
    });
  });
  document.querySelectorAll('[data-del-ap]').forEach(btn => {
    btn.addEventListener('click', async () => {
      if (!confirm('Delete this bill?')) return;
      try { await post('/Finance/DeletePayable?id=' + btn.dataset.delAp, null, 'DELETE'); reload(); }
      catch (e) { farmNotify(e.message); }
    });
  });
  document.querySelectorAll('[data-del-bank]').forEach(btn => {
    btn.addEventListener('click', async () => {
      if (!confirm('Delete this account movement?')) return;
      try { await post('/Finance/DeleteLedgerTransaction?id=' + btn.dataset.delBank, null, 'DELETE'); reload(); }
      catch (e) { farmNotify(e.message); }
    });
  });

  const openBank = mode => {
    const panel = document.getElementById('bankEntryPanel');
    panel.style.display = '';
    panel.dataset.mode = mode;
    document.getElementById('bankEntryTitle').textContent = mode === 'in' ? 'Record receipt / deposit' : mode === 'out' ? 'Record payment / withdrawal' : 'Transfer between accounts';
    document.getElementById('bankToWrap').style.display = mode === 'transfer' ? '' : 'none';
    document.getElementById('bank-tx-source').value = mode === 'transfer' ? 'transfer' : mode === 'out' ? 'expense' : 'sale';
    document.getElementById('bank-tx-date').value = ymd(new Date());
  };
  document.getElementById('bankDepositBtn')?.addEventListener('click', () => openBank('in'));
  document.getElementById('bankWithdrawBtn')?.addEventListener('click', () => openBank('out'));
  document.getElementById('bankTransferBtn')?.addEventListener('click', () => openBank('transfer'));
  document.getElementById('bankEntryClose')?.addEventListener('click', () => { document.getElementById('bankEntryPanel').style.display = 'none'; });

  document.getElementById('saveBankTx')?.addEventListener('click', async () => {
    const mode = document.getElementById('bankEntryPanel').dataset.mode || 'in';
    const amount = +document.getElementById('bank-tx-amount').value || 0;
    const accountId = +document.getElementById('bank-tx-account').value || 0;
    const date = document.getElementById('bank-tx-date').value;
    const source = document.getElementById('bank-tx-source').value;
    if (!amount || !accountId || !date) { farmNotify('Enter the date, account and amount.'); return; }
    if (mode !== 'transfer' && ['sale', 'capital', 'expense'].includes(source)) {
      if (!confirm('Use this only when the money was not already posted from Sales, Funding or Expenses. Continue?')) return;
    }
    const person = document.getElementById('bank-tx-person').value.trim();
    const note = document.getElementById('bank-tx-note').value.trim();
    const to = +document.getElementById('bank-tx-to').value || 0;
    if (mode === 'transfer' && (!to || to === accountId)) { farmNotify('Choose a different account to transfer to.'); return; }
    try {
      await post('/Finance/SaveLedgerTransaction', {
        date,
        kind: mode === 'transfer' ? 'Transfer' : mode === 'out' ? 'Expense' : 'Income',
        accountId,
        counterAccountId: mode === 'transfer' ? to : null,
        amount,
        category: source,
        notes: [person, note].filter(Boolean).join(' — ')
      });
      reload();
    } catch (e) { farmNotify(e.message); }
  });

  document.getElementById('addMoneyAccount')?.addEventListener('click', () => {
    const row = document.createElement('div');
    row.className = 'money-account-row';
    row.dataset.openingProtected = 'false';
    row.innerHTML = '<input data-ma-name placeholder="Account name"><select data-ma-type><option value="Cash">Cash</option><option value="Bank">Bank</option></select><div class="ma-opening-wrap"><span class="breed">Opening Rs</span><input type="number" data-ma-opening value="0" title="Set when creating the account"><small class="breed">Locks when non-zero or after first movement</small></div><label class="partner-active"><input type="checkbox" data-ma-active checked> Active</label>';
    document.getElementById('moneyAccountRows').appendChild(row);
  });

  document.getElementById('moneyAccountRows')?.addEventListener('click', async e => {
    const btn = e.target.closest('[data-set-opening]');
    if (!btn) return;
    const row = btn.closest('.money-account-row');
  const id = +btn.dataset.setOpening;
    if (!id) return;
    const raw = prompt('Enter the opening balance (Rs). This can be set once only.');
    if (raw === null) return;
    const amount = Number(String(raw).replace(/,/g, ''));
    if (!Number.isFinite(amount) || amount < 0) { farmNotify('Enter a valid opening balance of 0 or more.'); return; }
    if (!confirm('Set and lock this opening balance?')) return;
    try {
      await post('/Finance/SetOpeningBalance', { id, openingBalance: amount });
      reload();
    } catch (err) { farmNotify(err.message); }
  });

  document.getElementById('saveMoneyAccounts')?.addEventListener('click', async () => {
    const rows = [...document.querySelectorAll('#moneyAccountRows .money-account-row')];
    try {
      for (const row of rows) {
        const name = row.querySelector('[data-ma-name]').value.trim();
        if (!name) continue;
        const id = +row.dataset.accountId || null;
        const protectedOpening = row.dataset.openingProtected === 'true';
        const body = {
          id,
          name,
          kind: row.querySelector('[data-ma-type]').value,
          isActive: row.querySelector('[data-ma-active]').checked
        };
        if (!id || !protectedOpening) {
          body.openingBalance = +row.querySelector('[data-ma-opening]').value || 0;
        } else {
          body.openingBalance = +row.dataset.openingBalance || +row.querySelector('[data-ma-opening]').value || 0;
        }
        await post('/Finance/SaveMoneyAccount', body);
      }
      reload();
    } catch (e) { farmNotify(e.message); }
  });

  document.querySelectorAll('[data-budget]').forEach(inp => {
    inp.addEventListener('change', async () => {
      const parts = (monthEl?.value || '2026-01').split('-');
      try {
        await post('/Finance/SaveBudgetLine', {
          id: +inp.dataset.budgetId || null,
          year: +parts[0],
          month: +parts[1],
          category: inp.dataset.budget,
          plannedAmount: +inp.value || 0
        });
        reload();
      } catch (e) { farmNotify(e.message); }
    });
  });

  document.getElementById('addProfitPartner')?.addEventListener('click', () => {
    const row = document.createElement('div');
    row.className = 'profit-partner-row';
    row.innerHTML = '<input data-pp-name placeholder="Partner name"><input type="number" data-pp-share min="0" max="100" step="0.01" value="0"><label class="partner-active"><input type="checkbox" data-pp-active checked> Active</label><button type="button" class="btn btn-sm" data-pp-remove>Remove</button>';
    row.querySelector('[data-pp-remove]').onclick = () => row.remove();
    document.getElementById('profitPartnerRows').appendChild(row);
  });
  document.querySelectorAll('[data-pp-remove]').forEach(btn => {
    btn.addEventListener('click', () => {
      const row = btn.closest('.profit-partner-row');
      row.dataset.removed = '1';
      row.style.display = 'none';
      const box = row.querySelector('[data-pp-active]');
      if (box) box.checked = false;
    });
  });
  document.getElementById('saveProfitPartners')?.addEventListener('click', async () => {
    const rows = [...document.querySelectorAll('#profitPartnerRows .profit-partner-row')];
    const toSave = rows.map(row => ({
      row,
      name: row.querySelector('[data-pp-name]').value.trim(),
      id: +row.dataset.partnerId || null,
      active: row.dataset.removed !== '1' && row.querySelector('[data-pp-active]').checked,
      share: +row.querySelector('[data-pp-share]').value || 0
    })).filter(x => x.name || x.id);
    const activeTotal = toSave.filter(x => x.active).reduce((s, x) => s + x.share, 0);
    if (toSave.length && Math.abs(activeTotal - 100) > 0.01) {
      farmNotify('Active partners must add up to exactly 100% (now ' + activeTotal.toFixed(2) + '%).');
      return;
    }
    try {
      for (let i = 0; i < toSave.length; i++) {
        const x = toSave[i];
        if (!x.name) continue;
        await post('/Finance/SaveProfitPartner', {
          id: x.id,
          name: x.name,
          sharePercent: x.share,
          isActive: x.active,
          validatePercentTotal: i === toSave.length - 1
        });
      }
      reload();
    } catch (e) { farmNotify(e.message); }
  });

  const loadStatement = async () => {
    const from = document.getElementById('acc-from')?.value;
    const to = document.getElementById('acc-to')?.value;
    if (!from || !to) return;
    const res = await fetch('/Finance/Statement?from=' + encodeURIComponent(from) + '&to=' + encodeURIComponent(to));
    if (!res.ok) return;
    const data = await res.json();
    const lines = (data.incomeLines || []).map(x => '<tr><td style="padding-left:22px">' + x.label + '</td><td class="num-cell" style="color:var(--green-dark)">' + rs(x.amount) + '</td></tr>').join('');
    const costs = (data.expenseLines || []).map(x => '<tr><td style="padding-left:22px">' + x.label + '</td><td class="num-cell" style="color:#8a261c">' + rs(x.amount) + '</td></tr>').join('');
    const net = (+data.income || 0) - (+data.expense || 0);
    document.getElementById('plSub').textContent = from + ' → ' + to;
    document.getElementById('plRows').innerHTML =
      '<tr style="background:#F6F8F4"><td colspan="2" style="font-weight:800">MONEY THE FARM EARNED</td></tr>' +
      (lines || '<tr><td style="padding-left:22px">nothing recorded</td><td class="num-cell">' + rs(0) + '</td></tr>') +
      '<tr><td style="font-weight:800">Total earned</td><td class="num-cell" style="font-weight:800;color:var(--green-dark)">' + rs(data.income) + '</td></tr>' +
      '<tr style="background:#F6F8F4"><td colspan="2" style="font-weight:800">WHAT IT COST TO RUN</td></tr>' +
      costs +
      '<tr><td style="font-weight:800">Total costs</td><td class="num-cell" style="font-weight:800;color:#8a261c">' + rs(data.expense) + '</td></tr>' +
      '<tr style="background:' + (net < 0 ? 'var(--red-tint)' : 'var(--green-tint)') + '"><td style="font-weight:800">' + (net < 0 ? 'LOSS' : 'PROFIT') + ' for the period</td><td class="num-cell" style="font-weight:800">' + (net < 0 ? '– ' : '') + rs(Math.abs(net)) + '</td></tr>';
  };

  document.getElementById('acc-quick')?.addEventListener('change', () => {
    const v = document.getElementById('acc-quick').value;
    if (!v) return;
    const now = new Date();
    let from = new Date(now.getFullYear(), now.getMonth(), 1);
    let to = now;
    if (v === 'lm') { from = new Date(now.getFullYear(), now.getMonth() - 1, 1); to = new Date(now.getFullYear(), now.getMonth(), 0); }
    if (v === 'q') from = new Date(now.getFullYear(), now.getMonth() - 2, 1);
    if (v === 'y') from = new Date(now.getFullYear(), 0, 1);
    if (v === 'ly') { from = new Date(now.getFullYear() - 1, 0, 1); to = new Date(now.getFullYear() - 1, 11, 31); }
    if (v === 'all') from = new Date(2000, 0, 1);
    document.getElementById('acc-from').value = ymd(from);
    document.getElementById('acc-to').value = ymd(to);
    loadStatement();
  });
  document.getElementById('acc-from')?.addEventListener('change', loadStatement);
  document.getElementById('acc-to')?.addEventListener('change', loadStatement);
  document.getElementById('plCsv')?.addEventListener('click', () => {
    const rows = [...document.querySelectorAll('#plRows tr')].map(tr => [...tr.cells].map(td => '"' + td.textContent.trim().replaceAll('"', '""') + '"').join(','));
    const blob = new Blob([rows.join('\n')], { type: 'text/csv' });
    const a = document.createElement('a');
    a.href = URL.createObjectURL(blob);
    a.download = 'profit-and-loss.csv';
    a.click();
  });

  document.getElementById('pay-month')?.addEventListener('change', e => {
    location.href = '/Finance?month=' + encodeURIComponent(e.target.value) + '&tab=salary';
  });

  document.getElementById('addPartnerWithdrawal')?.addEventListener('click', async () => {
    const shareholder = document.getElementById('pw-partner')?.value?.trim();
    const amount = +document.getElementById('pw-amt')?.value || 0;
    const date = document.getElementById('pw-date')?.value;
    const accountId = +document.getElementById('pw-account')?.value || 0;
    const note = document.getElementById('pw-note')?.value?.trim() || '';
    if (!shareholder || !amount || !date) { farmNotify('Enter partner, date and amount.'); return; }
    if (!accountId) { farmNotify('Choose the Cash/Bank account the payment came from.'); return; }
    try {
      await post('/Finance/AddPartnerWithdrawal', { partner: shareholder, amount, date, accountId, note });
      reload();
    } catch (e) { farmNotify(e.message); }
  });

  document.getElementById('saveMonthlyCashCount')?.addEventListener('click', async () => {
    const month = monthEl?.value;
    if (!month) { farmNotify('Choose a month first.'); return; }
    try {
      await post('/Finance/SaveMonthlyCashCount', {
        month,
        farmCashCounted: +document.getElementById('cc-cash')?.value || 0,
        bankStatementBalance: +document.getElementById('cc-bank')?.value || 0,
        note: document.getElementById('cc-note')?.value?.trim() || ''
      });
      reload();
    } catch (e) { farmNotify(e.message); }
  });

  document.getElementById('closeFinanceMonth')?.addEventListener('click', async () => {
    const month = monthEl?.value || document.querySelector('[data-fin-month]')?.textContent?.trim();
    const key = monthEl?.value;
    if (!key) { farmNotify('Choose a month first.'); return; }
    const ok = window.GoatRecords?.showConfirm
      ? await window.GoatRecords.showConfirm('Close ' + key + '? No one can edit entries in this month until an admin re-opens it.')
      : confirm('Close ' + key + '?');
    if (!ok) return;
    try {
      await post('/Finance/CloseFinanceMonth', {
        month: key,
        farmCashCounted: +document.getElementById('cc-cash')?.value || 0,
        bankStatementBalance: +document.getElementById('cc-bank')?.value || 0,
        note: document.getElementById('cc-note')?.value?.trim() || ''
      });
      farmNotify('Month ' + key + ' closed — edits are blocked until an admin re-opens it.', 'success');
      reload();
    } catch (e) { farmNotify(e.message); }
  });

  document.getElementById('reopenFinanceMonth')?.addEventListener('click', async () => {
    const key = monthEl?.value;
    if (!key) return;
    const reason = prompt('Reason for re-opening ' + key + ':');
    if (reason == null || !reason.trim()) { farmNotify('Enter a reason.'); return; }
    try {
      await post('/Finance/ReopenFinanceMonth', { month: key, reason: reason.trim() });
      reload();
    } catch (e) { farmNotify(e.message); }
  });
})();
