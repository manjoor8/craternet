(function () {
    'use strict';

    const form = document.getElementById('invoice-form');
    if (!form) return;

    const tbody = document.querySelector('#lines tbody');
    const template = document.getElementById('line-template');
    const catalogNode = document.getElementById('catalog-data');
    const companyNode = document.getElementById('company-data');

    const catalog = catalogNode ? JSON.parse(catalogNode.textContent || '[]') : [];
    const company = companyNode ? JSON.parse(companyNode.textContent || '{}') : { symbol: '', decimals: 2 };

    const discountType = form.querySelector('[name="Form.DiscountType"]');
    const discountValue = form.querySelector('[name="Form.DiscountValue"]');

    function money(value) {
        const number = Number(value) || 0;
        return (company.symbol || '') + number.toLocaleString('en-US', {
            minimumFractionDigits: company.decimals ?? 2,
            maximumFractionDigits: company.decimals ?? 2
        });
    }

    function setText(id, value) {
        const element = document.getElementById(id);
        if (element) element.textContent = money(value);
    }

    function reindex() {
        tbody.querySelectorAll('tr.line').forEach(function (row, index) {
            row.querySelectorAll('[name]').forEach(function (input) {
                input.name = input.name.replace(/Form\.Lines\[\d+\]/, 'Form.Lines[' + index + ']');
            });
        });
    }

    function numberFrom(row, selector) {
        const element = row.querySelector(selector);
        if (!element) return 0;
        const value = parseFloat(element.value);
        return Number.isFinite(value) ? value : 0;
    }

    function compute() {
        let subtotal = 0;
        let tax = 0;

        tbody.querySelectorAll('tr.line').forEach(function (row) {
            const quantity = numberFrom(row, '.line-qty');
            const rate = numberFrom(row, '.line-price');
            const discount = Math.min(Math.max(numberFrom(row, '.line-disc'), 0), 100);
            const taxPercent = Math.max(numberFrom(row, '.line-tax'), 0);

            const gross = quantity * rate;
            const net = gross - (gross * discount / 100);
            const lineTax = net * taxPercent / 100;

            const cell = row.querySelector('.line-total');
            if (cell) cell.textContent = money(net + lineTax);

            subtotal += net;
            tax += lineTax;
        });

        const type = discountType ? discountType.value : 'fixed';
        const rawValue = discountValue ? (parseFloat(discountValue.value) || 0) : 0;
        let discount = type === 'percent' ? (subtotal * rawValue / 100) : rawValue;
        discount = Math.min(Math.max(discount, 0), subtotal);

        setText('sum-subtotal', subtotal);
        setText('sum-discount', discount);
        setText('sum-tax', tax);
        setText('sum-total', subtotal - discount + tax);
    }

    function addLine() {
        const key = tbody.querySelectorAll('tr.line').length;
        tbody.insertAdjacentHTML('beforeend', template.innerHTML.replace(/__i__/g, String(key)));
        reindex();

        const rows = tbody.querySelectorAll('tr.line');
        const row = rows[rows.length - 1];
        const name = row.querySelector('.line-name');
        if (name) name.focus();

        compute();
    }

    form.addEventListener('click', function (event) {
        if (event.target.closest('#add-line')) {
            event.preventDefault();
            addLine();
            return;
        }

        const remove = event.target.closest('.remove-line');
        if (!remove) return;

        event.preventDefault();
        const rows = tbody.querySelectorAll('tr.line');
        if (rows.length === 1) {
            // Keep one row but clear it.
            rows[0].querySelectorAll('input').forEach(function (input) {
                if (input.type !== 'hidden') input.value = '';
            });
            const qty = rows[0].querySelector('.line-qty');
            if (qty) qty.value = '1';
        } else {
            remove.closest('tr').remove();
        }
        reindex();
        compute();
    });

    form.addEventListener('input', function (event) {
        const nameInput = event.target.closest('.line-name');
        if (nameInput) {
            const typed = nameInput.value.trim().toLowerCase();
            const match = catalog.find(function (item) {
                return item.name && item.name.toLowerCase() === typed;
            });

            if (match) {
                const row = nameInput.closest('tr');
                const price = row.querySelector('.line-price');
                if (price && !(parseFloat(price.value) > 0)) price.value = match.price;
                const unit = row.querySelector('.line-unit');
                if (unit && !unit.value) unit.value = match.unit || '';
                const description = row.querySelector('.line-desc');
                if (description && !description.value) description.value = match.description || '';
            }
        }
        compute();
    });

    form.addEventListener('change', compute);

    // Choosing a customer defaults the invoice currency to that customer's currency.
    const customerSelect = document.getElementById('invoice-customer');
    const currencySelect = document.getElementById('invoice-currency');
    if (customerSelect && currencySelect) {
        customerSelect.addEventListener('change', function () {
            const option = customerSelect.options[customerSelect.selectedIndex];
            const code = option ? option.getAttribute('data-currency') : null;
            if (!code) return;
            const match = Array.prototype.find.call(currencySelect.options, function (item) {
                return item.value.toUpperCase() === code.toUpperCase();
            });
            if (match) currencySelect.value = match.value;
        });
    }

    compute();
})();
