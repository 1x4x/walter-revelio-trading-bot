window.turtleChart = {
    draw(container, bars, levels, markers, daily) {
        const canvas = container.querySelector("canvas");
        const tip = container.querySelector(".tooltip");
        const ctx = canvas.getContext("2d");
        const colors = { buy: "#60a5fa", win: "#43dda7", loss: "#fb7185", flat: "#a7b3c5" };
        const labels = { buy: "Buy", win: "Winning sell", loss: "Losing sell", flat: "Break-even sell" };
        const lines = { breakout: "#9b8cff", trail: "#e9ab61", stop: "#e4778c" };
        const price = new Intl.NumberFormat(undefined, { maximumSignificantDigits: 9 });
        const date = value => new Date(value).toISOString().slice(0, daily ? 10 : 16).replace("T", " ");
        let min = Infinity, max = -Infinity;
        for (let i = 0; i < bars.length; i++) {
            min = Math.min(min, bars[i].low);
            max = Math.max(max, bars[i].high);
            for (const value of Object.values(levels[i])) {
                if (value == null) continue;
                min = Math.min(min, value);
                max = Math.max(max, value);
            }
        }
        const pad = (max - min || max * .02) * .1;
        min -= pad;
        max += pad;

        let width, height, bottom, right, step;
        const left = 15, top = 14;
        const x = i => left + (i + .5) * step;
        const y = value => top + (max - value) / (max - min) * (bottom - top);
        const render = (hover = -1) => {
            width = container.clientWidth;
            height = container.clientHeight;
            right = Math.max(left + 1, width - 95);
            bottom = height - 33;
            step = (right - left) / bars.length;
            const ratio = window.devicePixelRatio || 1;
            if (canvas.width !== Math.round(width * ratio) || canvas.height !== Math.round(height * ratio)) {
                canvas.width = Math.round(width * ratio);
                canvas.height = Math.round(height * ratio);
            }
            ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
            ctx.clearRect(0, 0, width, height);
            ctx.font = "11px system-ui";
            ctx.textBaseline = "middle";
            for (let i = 0; i <= 5; i++) {
                const value = min + (max - min) * i / 5;
                const py = y(value);
                ctx.strokeStyle = "#253247";
                ctx.beginPath();
                ctx.moveTo(left, py);
                ctx.lineTo(right, py);
                ctx.stroke();
                ctx.fillStyle = "#9caec7";
                ctx.fillText(price.format(value), right + 8, py);
            }
            const ticks = width > 720 ? 6 : width > 430 ? 4 : 2;
            for (let i = 0; i < ticks; i++) {
                const index = Math.round((bars.length - 1) * i / (ticks - 1));
                const label = date(bars[index].time);
                const labelX = Math.max(left, Math.min(x(index) - ctx.measureText(label).width / 2, right - ctx.measureText(label).width));
                ctx.fillStyle = "#9caec7";
                ctx.fillText(label, labelX, bottom + 17);
            }
            for (const [field, color] of Object.entries(lines)) {
                ctx.strokeStyle = color;
                ctx.globalAlpha = field === "stop" ? .85 : .55;
                ctx.beginPath();
                let previous = null;
                for (let i = 0; i < bars.length; i++) {
                    const value = levels[i][field];
                    if (value != null) {
                        if (previous == null) ctx.moveTo(x(i) - step / 2, y(value));
                        else ctx.lineTo(x(i) - step / 2, y(value));
                        ctx.lineTo(x(i) + step / 2, y(value));
                    }
                    previous = value;
                }
                ctx.stroke();
                ctx.globalAlpha = 1;
            }
            const body = Math.max(.65, Math.min(8, step * .64));
            for (let i = 0; i < bars.length; i++) {
                const bar = bars[i];
                ctx.strokeStyle = ctx.fillStyle = bar.close >= bar.open ? "#68b9a7" : "#b37788";
                ctx.beginPath();
                ctx.moveTo(x(i), y(bar.high));
                ctx.lineTo(x(i), y(bar.low));
                ctx.stroke();
                ctx.fillRect(x(i) - body / 2, Math.min(y(bar.open), y(bar.close)), body, Math.max(1, Math.abs(y(bar.open) - y(bar.close))));
            }
            if (hover >= 0) {
                ctx.strokeStyle = "#7285a2";
                ctx.setLineDash([4, 4]);
                ctx.beginPath();
                ctx.moveTo(x(hover), top);
                ctx.lineTo(x(hover), bottom);
                ctx.stroke();
                ctx.setLineDash([]);
            }
            const sellLabels = [];
            for (const marker of markers) {
                const px = x(marker.index), py = y(marker.price);
                const buy = marker.kind === "buy";
                ctx.fillStyle = colors[marker.kind];
                ctx.strokeStyle = "#0e1726";
                ctx.beginPath();
                ctx.moveTo(px, py);
                ctx.lineTo(px - 6, py + (buy ? 10 : -10));
                ctx.lineTo(px + 6, py + (buy ? 10 : -10));
                ctx.closePath();
                ctx.fill();
                ctx.stroke();
                if (marker.result)
                    sellLabels.push({ px, py, marker });
            }
            const placed = [];
            ctx.font = "600 11px system-ui";
            for (const { px, py, marker } of sellLabels) {
                const labelWidth = ctx.measureText(marker.result).width + 10;
                const labelHeight = 17;
                const candidates = [
                    [px + 8, py - 19], [px - labelWidth - 8, py - 19],
                    [px + 8, py + 4], [px - labelWidth - 8, py + 4]
                ];
                const fit = candidates.find(([lx, ly]) =>
                    lx >= left && lx + labelWidth <= right && ly >= top && ly + labelHeight <= bottom &&
                    !placed.some(box => lx < box.x + box.w && lx + labelWidth > box.x &&
                        ly < box.y + box.h && ly + labelHeight > box.y));
                if (!fit)
                    continue;
                const [lx, ly] = fit;
                placed.push({ x: lx, y: ly, w: labelWidth, h: labelHeight });
                ctx.fillStyle = "#0e1726";
                ctx.fillRect(lx, ly, labelWidth, labelHeight);
                ctx.fillStyle = colors[marker.kind];
                ctx.fillText(marker.result, lx + 5, ly + labelHeight / 2);
            }
        };
        container.chartObserver?.disconnect();
        container.chartObserver = new ResizeObserver(() => {
            if (container.isConnected) render();
            else container.chartObserver.disconnect();
        });
        container.chartObserver.observe(container);
        canvas.onpointermove = event => {
            const index = Math.floor((event.offsetX - left) / step);
            if (index < 0 || index >= bars.length) {
                canvas.onpointerleave();
                return;
            }
            render(index);
            const bar = bars[index];
            tip.textContent = [
                date(bar.time) + (daily ? "" : " UTC"),
                "O " + price.format(bar.open) + "   H " + price.format(bar.high),
                "L " + price.format(bar.low) + "   C " + price.format(bar.close),
                ...markers.filter(m => m.index === index).map(m =>
                    labels[m.kind] + " · " + price.format(m.price) + (m.result ? " · " + m.result : ""))
            ].join("\n");
            tip.hidden = false;
            tip.style.left = Math.max(6, Math.min(event.offsetX + 12, width - tip.offsetWidth - 8)) + "px";
            tip.style.top = "18px";
        };
        canvas.onpointerleave = () => { tip.hidden = true; render(); };
        tip.hidden = true;
        render();
    }
};
