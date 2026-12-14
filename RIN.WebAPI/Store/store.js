// The Red Bean store page. It runs in the client's browser (a Chromium of 2012), so ES5 only: no arrow functions,
// no let/const, no fetch, no promises. The client answers questions about the player through window.Red5.
(function () {
    "use strict";

    var Red5 = window.Red5 || {};

    var state = {
        products: [],
        categories: [],
        user: { rb_balance: 0, sex: 2 },
        unlocks: null,
        inventory: null,
        view: { kind: "specials", id: 0 },
        search: "",
        sort: "featured",
        filters: [
            { key: "unowned", name: "Unowned Only", checked: false },
            { key: "affordable", name: "Affordable Only", checked: false },
            { key: "male", name: "Exclude Female Only", checked: false },
            { key: "female", name: "Exclude Male Only", checked: false }
        ],
        modalProduct: null,
        modalBundle: null,
        buying: false
    };

    function $(id) { return document.getElementById(id); }

    function client(name) {
        return typeof Red5[name] === "function";
    }

    function call(name) {
        if (!client(name))
            return undefined;
        try {
            return Red5[name].apply(Red5, Array.prototype.slice.call(arguments, 1));
        } catch (e) {
            if (window.console) console.log("Red5." + name + " failed: " + e);
            return undefined;
        }
    }

    function sound(name) { call("play_sound", name); }

    function request(method, url, body, done) {
        var xhr = new XMLHttpRequest();
        xhr.open(method, url, true);
        xhr.onreadystatechange = function () {
            if (xhr.readyState !== 4)
                return;
            var data = null;
            try { data = JSON.parse(xhr.responseText); } catch (e) { data = null; }
            done(xhr.status >= 200 && xhr.status < 300, data);
        };
        if (body !== null) {
            xhr.setRequestHeader("Content-Type", "application/json");
            xhr.send(JSON.stringify(body));
        } else {
            xhr.send();
        }
    }

    function escapeHtml(text) {
        return String(text === undefined || text === null ? "" : text)
            .replace(/&/g, "&amp;").replace(/</g, "&lt;").replace(/>/g, "&gt;").replace(/"/g, "&quot;");
    }

    function formatNumber(n) {
        return String(Math.round(n)).replace(/\B(?=(\d{3})+(?!\d))/g, ",");
    }

    // ---- Catalog -------------------------------------------------------------------------------------------------

    function categoryName(id) {
        for (var i = 0; i < state.categories.length; i++) {
            if (state.categories[i].id === id)
                return state.categories[i].name;
        }
        return "";
    }

    function categoryTree() {
        var roots = [], i, j;
        var bySequence = function (a, b) { return (a.sequence || 0) - (b.sequence || 0); };
        for (i = 0; i < state.categories.length; i++) {
            if (!state.categories[i].parent_id)
                roots.push({ cat: state.categories[i], children: [] });
        }
        roots.sort(function (a, b) { return bySequence(a.cat, b.cat); });
        for (i = 0; i < roots.length; i++) {
            for (j = 0; j < state.categories.length; j++) {
                if (state.categories[j].parent_id === roots[i].cat.id)
                    roots[i].children.push(state.categories[j]);
            }
            roots[i].children.sort(bySequence);
        }
        // Only categories that sell something, the 2014 tree has a few empty ones
        return roots.filter(function (root) {
            root.children = root.children.filter(function (c) { return countIn(c.id) > 0; });
            return countIn(root.cat.id) > 0;
        });
    }

    function countIn(categoryId) {
        var n = 0;
        for (var i = 0; i < state.products.length; i++) {
            var p = state.products[i];
            if (p.category_id === categoryId || p.category_parent_id === categoryId)
                n++;
        }
        return n;
    }

    function prepareProducts(products) {
        for (var i = 0; i < products.length; i++) {
            var p = products[i];
            p.bundles = p.bundles || [];
            p.selected_bundle = p.bundles[0] || null;
            p.category_name = categoryName(p.category_id);
            p.owned = false;
        }
        return products;
    }

    function priceOf(bundle) {
        return bundle && bundle.current_price ? bundle.current_price.amount : 0;
    }

    function markOwned() {
        for (var i = 0; i < state.products.length; i++) {
            var p = state.products[i];
            if (!p.permanent)
                continue;
            if (p.sdb_type === "item")
                p.owned = !!(state.inventory && state.inventory[String(p.sdb_id)]);
            else
                p.owned = isUnlocked(p.sdb_type, p.sdb_id);
        }
    }

    // Unlocks with an expiration time are rentals, they don't count as owned
    function isUnlocked(type, id) {
        var list = state.unlocks && state.unlocks[type];
        var entry = list && list[String(id)];
        if (!entry)
            return false;
        return !(entry.global && entry.global.expiration_time);
    }

    // ---- Views ---------------------------------------------------------------------------------------------------

    function visibleProducts() {
        var view = state.view, term = state.search.toLowerCase();
        var list = state.products.filter(function (p) {
            if (term)
                return (p.name || "").toLowerCase().indexOf(term) >= 0 || (p.category_name || "").toLowerCase().indexOf(term) >= 0;
            if (view.kind === "specials")
                return !p.owned && (p.featured || p.best_discount > 0);
            if (view.kind === "tokens")
                return p.family === "tokens";
            if (view.kind === "wishlist")
                return p.on_wishlist;
            if (view.kind === "category" && view.id)
                return p.category_id === view.id || p.category_parent_id === view.id;
            return true;
        });

        // Without featured products the specials show the newest ones
        if (!term && view.kind === "specials" && list.length === 0)
            list = state.products.filter(function (p) { return !p.owned; }).sort(byNewest).slice(0, 12);

        list = list.filter(passesFilters);
        return list.sort(sorter());
    }

    function passesFilters(p) {
        for (var i = 0; i < state.filters.length; i++) {
            var f = state.filters[i];
            if (!f.checked)
                continue;
            if (f.key === "unowned" && p.owned) return false;
            if (f.key === "affordable" && priceOf(p.selected_bundle) > state.user.rb_balance) return false;
            if (f.key === "male" && p.sex === 1) return false;
            if (f.key === "female" && p.sex === 0) return false;
        }
        return true;
    }

    function byNewest(a, b) { return (b.created_at || "").localeCompare(a.created_at || ""); }

    function sorter() {
        if (state.sort === "name") return function (a, b) { return (a.name || "").localeCompare(b.name || ""); };
        if (state.sort === "price") return function (a, b) { return priceOf(a.selected_bundle) - priceOf(b.selected_bundle); };
        if (state.sort === "newest") return byNewest;
        return function (a, b) { return (b.featured ? 1 : 0) - (a.featured ? 1 : 0) || byNewest(a, b); };
    }

    function viewTitle() {
        if (state.search) return "Search Results for \"" + state.search + "\"";
        if (state.view.kind === "specials") return "Special Offers";
        if (state.view.kind === "tokens") return "Vending Tokens";
        if (state.view.kind === "wishlist") return "My Wish List";
        if (state.view.kind === "category" && state.view.id) return categoryName(state.view.id);
        return "All Items";
    }

    // ---- Rendering -----------------------------------------------------------------------------------------------

    function pictureHtml(p, large) {
        var cls = "picture kind_" + (p.image_kind || "none") + (large ? " large" : "");
        if (p.image_kind === "picture")
            return "<div class=\"" + cls + "\" style=\"background-image:url('" + escapeHtml(p.image_url) + "')\"></div>";
        if (p.image_kind === "icon")
            return "<div class=\"" + cls + "\"><img src=\"" + escapeHtml(p.image_url) + "\"></div>";
        return "<div class=\"" + cls + "\"><div class=\"placeholder\">" + escapeHtml(p.category_name || p.sdb_type) + "</div></div>";
    }

    function genderText(sex) {
        if (sex === 0) return "Male only";
        if (sex === 1) return "Female only";
        return "";
    }

    function renderSidebar() {
        var html = [], tree = categoryTree(), i, j;
        var item = function (kind, id, name, extra) {
            var selected = !state.search && state.view.kind === kind && (kind !== "category" || state.view.id === id);
            html.push("<li class=\"" + (extra || "") + (selected ? " selected" : "") + "\" data-view=\"" + kind + "\" data-id=\"" + id + "\">" + escapeHtml(name) + "</li>");
        };

        item("specials", 0, "Special Offers");
        if (state.products.some(function (p) { return p.family === "tokens"; }))
            item("tokens", 0, "Vending Tokens");
        for (i = 0; i < tree.length; i++) {
            item("category", tree[i].cat.id, tree[i].cat.name, "group_start");
            for (j = 0; j < tree[i].children.length; j++)
                item("category", tree[i].children[j].id, tree[i].children[j].name, "subcat");
        }
        item("category", 0, "All Items", "group_start");
        item("wishlist", 0, "My Wish List");
        $("categories").innerHTML = html.join("");

        var filters = [];
        for (i = 0; i < state.filters.length; i++)
            filters.push("<li data-filter=\"" + i + "\" class=\"" + (state.filters[i].checked ? "checked" : "") + "\">" + escapeHtml(state.filters[i].name) + "</li>");
        $("filters").innerHTML = filters.join("");
    }

    function renderProducts() {
        var list = visibleProducts(), html = [];
        for (var i = 0; i < list.length; i++) {
            var p = list[i];
            var price = p.bundles.length > 1 ? "from " + formatNumber(priceOf(p.bundles[0])) : formatNumber(priceOf(p.selected_bundle));
            html.push(
                "<div class=\"product\" data-product=\"" + p.id + "\">" +
                pictureHtml(p, false) +
                (p.owned ? "<div class=\"owned\">Owned</div>" : "") +
                (p.on_wishlist ? "<div class=\"wished\">&#9733;</div>" : "") +
                "<div class=\"name\">" + escapeHtml(p.name) + "</div>" +
                "<div class=\"category\">" + escapeHtml(p.category_name) + "</div>" +
                "<div class=\"gender\">" + genderText(p.sex) + "</div>" +
                "<div class=\"price\">" + price + "<i class=\"rb\"></i></div>" +
                "</div>");
        }
        $("products").innerHTML = html.join("");
        $("empty").style.display = list.length === 0 && state.products.length > 0 ? "block" : "none";
        $("view_title").innerHTML = escapeHtml(viewTitle());
        $("sort").value = state.sort;
    }

    function renderBalance() {
        $("balance_amount").innerHTML = formatNumber(state.user.rb_balance);
    }

    function render() {
        renderSidebar();
        renderProducts();
        renderBalance();
    }

    // ---- Product dialog ------------------------------------------------------------------------------------------

    function findProduct(id) {
        for (var i = 0; i < state.products.length; i++) {
            if (state.products[i].id === id)
                return state.products[i];
        }
        return null;
    }

    function openProduct(p) {
        state.modalProduct = p;
        state.modalBundle = p.selected_bundle;
        state.buying = false;
        $("modal_title").innerHTML = "Red Bean Purchase";
        $("modal_image").outerHTML = pictureHtml(p, true).replace("<div class=\"", "<div id=\"modal_image\" class=\"");
        $("modal_name").innerHTML = escapeHtml(p.name);
        $("modal_category").innerHTML = escapeHtml(p.category_name);
        $("modal_description").innerHTML = escapeHtml(p.description || p.sdb_description);
        $("modal_instructions").innerHTML = escapeHtml(p.instructions);

        var options = [];
        for (var i = 0; i < p.bundles.length; i++) {
            var b = p.bundles[i];
            options.push("<option value=\"" + i + "\">" + (b.duration ? escapeHtml(b.duration) : b.quantity + "x") + " for " + formatNumber(priceOf(b)) + " RB</option>");
        }
        $("modal_bundles").innerHTML = options.join("");
        $("modal_bundles").style.display = p.bundles.length > 1 ? "inline-block" : "none";

        setMessage("", "");
        renderModal();
        $("modal").className = "modal_background open";
    }

    function renderModal() {
        var p = state.modalProduct, b = state.modalBundle;
        if (!p)
            return;
        var price = priceOf(b), after = state.user.rb_balance - price;
        var forSale = !!b && !p.owned;

        $("modal_bundle_detail").innerHTML = !p.permanent && b ? (b.duration ? "Duration: " + escapeHtml(b.duration) : "Quantity: " + b.quantity) : "";
        $("modal_gender").innerHTML = p.sex !== 2 && p.sex !== undefined && p.sex !== state.user.sex
            ? "This item is for " + (p.sex === 0 ? "male" : "female") + " characters only! You can change your gender in any New You terminal."
            : "";
        $("modal_balance").innerHTML = formatNumber(state.user.rb_balance);
        $("modal_price").innerHTML = formatNumber(price);
        $("modal_after").innerHTML = formatNumber(after);
        $("modal_after").className = after < 0 ? "negative" : "";
        $("modal_purchase").style.display = forSale ? "block" : "none";
        $("modal_wishlist").innerHTML = p.owned ? "" : (p.on_wishlist ? "Remove from Wish List" : "Add to Wish List");

        $("modal_buy").style.display = forSale && after >= 0 ? "inline-block" : "none";
        $("modal_buy").className = "btn btn_green" + (state.buying ? " disabled" : "");
        $("modal_cancel").style.display = forSale ? "inline-block" : "none";
        $("modal_ok").style.display = forSale ? "none" : "inline-block";

        // The balance and the owned state can arrive after the dialog opened, so these follow them
        if (state.stateMessage)
            setMessage("", "");
        if (p.owned && !$("modal_message").innerHTML)
            setMessage("You already own this. It can be bought only once.", "", true);
        else if (forSale && after < 0 && !$("modal_message").innerHTML)
            setMessage("You don't have enough Red Beans to buy this.", "error", true);
    }

    function setMessage(text, kind, fromState) {
        state.stateMessage = !!fromState;
        $("modal_message").innerHTML = escapeHtml(text);
        $("modal_message").className = "message " + kind;
    }

    function closeModal() {
        state.modalProduct = null;
        $("modal").className = "modal_background";
    }

    function buy() {
        var p = state.modalProduct, b = state.modalBundle;
        if (!p || !b || state.buying)
            return;
        state.buying = true;
        setMessage("Purchasing...", "");
        renderModal();

        request("POST", "/store/products/purchase", { product_family: p.family, product_id: b.product_id || p.id, price_id: b.current_price.id }, function (ok, data) {
            state.buying = false;
            if (ok && data && data.success) {
                state.user.rb_balance -= priceOf(b);
                if (p.permanent)
                    p.owned = true;
                $("modal_title").innerHTML = "Purchase Successful!";
                $("modal_purchase").style.display = "none";
                $("modal_buy").style.display = "none";
                $("modal_cancel").style.display = "none";
                $("modal_ok").style.display = "inline-block";
                $("modal_wishlist").innerHTML = "";
                setMessage("Thanks for your purchase!", "success");
                render();
                return;
            }
            setMessage(data && data.msg ? data.msg : "The store is unavailable, nothing was charged.", "error");
            renderModal();
        });
    }

    function toggleWishlist() {
        var p = state.modalProduct;
        if (!p || p.owned)
            return;
        p.on_wishlist = !p.on_wishlist;
        request("POST", "/store/products/" + (p.on_wishlist ? "add_to_wishlist" : "remove_from_wishlist"), { sdb_type: p.sdb_type, sdb_id: p.sdb_id }, function () {});
        renderModal();
        renderProducts();
    }

    // ---- Events --------------------------------------------------------------------------------------------------

    function closest(el, test) {
        while (el && el !== document) {
            if (test(el))
                return el;
            el = el.parentNode;
        }
        return null;
    }

    document.addEventListener("click", function (e) {
        var action = closest(e.target, function (el) { return el.getAttribute && el.getAttribute("data-action"); });
        if (action) {
            var name = action.getAttribute("data-action");
            if (action.className.indexOf("btn") >= 0)
                sound("Play_SFX_WebUI_ButtonClick");
            if (name === "close") call("close_window");
            else if (name === "close-modal") closeModal();
            else if (name === "buy") buy();
            else if (name === "wishlist") toggleWishlist();
            else if (name === "clear-search") setSearch("");
            return;
        }

        var view = closest(e.target, function (el) { return el.getAttribute && el.getAttribute("data-view"); });
        if (view) {
            state.view = { kind: view.getAttribute("data-view"), id: parseInt(view.getAttribute("data-id"), 10) || 0 };
            setSearch("");
            return;
        }

        var filter = closest(e.target, function (el) { return el.getAttribute && el.getAttribute("data-filter"); });
        if (filter) {
            var f = state.filters[parseInt(filter.getAttribute("data-filter"), 10)];
            f.checked = !f.checked;
            render();
            return;
        }

        var product = closest(e.target, function (el) { return el.getAttribute && el.getAttribute("data-product"); });
        if (product) {
            openProduct(findProduct(parseInt(product.getAttribute("data-product"), 10)));
            return;
        }

        if (e.target === $("modal"))
            closeModal();
    }, false);

    function setSearch(term) {
        state.search = term;
        $("search").value = term;
        $("search").parentNode.className = "search" + (term ? " active" : "");
        render();
    }

    $("search").addEventListener("keyup", function (e) {
        if (e.keyCode === 27)
            return;
        setSearch($("search").value);
    }, false);

    // The client only hands keystrokes to the page while it's in type target mode
    $("search").addEventListener("focus", function () { call("enable_type_target", true); }, false);
    $("search").addEventListener("blur", function () { call("enable_type_target", false); }, false);

    $("sort").addEventListener("change", function () {
        state.sort = $("sort").value;
        renderProducts();
    }, false);

    $("modal_bundles").addEventListener("change", function () {
        var p = state.modalProduct;
        state.modalBundle = p.bundles[parseInt($("modal_bundles").value, 10)];
        p.selected_bundle = state.modalBundle;
        setMessage("", "");
        renderModal();
    }, false);

    document.addEventListener("keydown", function (e) {
        if (e.keyCode !== 27)
            return;
        if (state.modalProduct)
            closeModal();
        else
            call("close_window");
    }, false);

    // ---- Start ---------------------------------------------------------------------------------------------------

    function query(name) {
        var match = new RegExp("[?&]" + name + "=([^&]*)").exec(window.location.search);
        return match ? decodeURIComponent(match[1]) : null;
    }

    // The client opens /store, /store/vip, /store/vending_tokens, /store/billing/packages, or
    // /store/product_overview?sdb_type=..&sdb_id=.. for a product the game links to
    function openStartView() {
        var path = window.location.pathname;
        if (/vending_tokens$/.test(path))
            state.view = { kind: "tokens", id: 0 };

        if (/product_overview$/.test(path)) {
            var type = query("sdb_type"), id = parseInt(query("sdb_id"), 10);
            for (var i = 0; i < state.products.length; i++) {
                if (state.products[i].sdb_type === type && state.products[i].sdb_id === id) {
                    render();
                    openProduct(state.products[i]);
                    return;
                }
            }
        }
        render();
    }

    var pending = 2;
    function loaded() {
        if (--pending > 0)
            return;
        state.products = prepareProducts(state.products);
        markOwned();
        $("loading").style.display = "none";
        openStartView();
    }

    $("loading").style.display = "block";

    request("GET", "/store/categories", null, function (ok, data) {
        state.categories = ok && data ? data : [];
        loaded();
    });

    request("GET", "/store/products", null, function (ok, data) {
        state.products = ok && data ? data : [];
        loaded();
    });

    request("GET", "/store/cafe/users", null, function (ok, data) {
        var user = ok && data && data[0];
        if (!user)
            return;
        if (!client("get_player_wallet"))
            state.user.rb_balance = user.rb_balance || 0;
        state.user.sex = user.sex;
        renderBalance();
        renderModal();
    });

    call("get_player_wallet", function (wallet) {
        if (wallet && wallet.redbeans) {
            state.user.rb_balance = wallet.redbeans.amount || 0;
            renderBalance();
            renderModal();
        }
    });

    call("get_unlocks", function (unlocks) {
        state.unlocks = unlocks || {};
        markOwned();
        if (pending === 0) render();
    });

    call("get_inventory", null, function (inventory) {
        state.inventory = {};
        var items = (inventory && inventory.items) || [];
        for (var i = 0; i < items.length; i++)
            state.inventory[String(items[i].item_sdb_id)] = true;
        markOwned();
        if (pending === 0) render();
    });
})();
