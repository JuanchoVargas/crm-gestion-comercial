import { Workbook } from "exceljs";
import { saveAs } from "file-saver";
import { exportDataGrid } from "devextreme/excel_exporter";
import { customizeCellFechas } from "@/utils/fechas";
import { showError, showWarning } from "@/utils/confirm";
import { escapeHtml, mensajeDeError } from "@/utils/errores";

const FORMATO_PESOS = '"$" #,##0';
const FORMATO_NUMERO = "#,##0.##";
// Último recurso si la grid no avisa nada: exportar ~1.000 filas toma segundos.
const TIEMPO_MAXIMO_MS = 120_000;

/**
 * Exportación de una DxDataGrid a Excel desde su `onExporting` (oct 2026).
 *
 * Por qué existe: en DevExtreme 23 el botón "Exportar todo a Excel" de <DxExport>
 * NO exporta nada por sí solo; solo dispara `onExporting`. Varias grids tenían el
 * botón sin ese handler y al pulsarlo no pasaba nada (Clientes, Proveedores,
 * Entradas…). Todas pasan ahora por aquí.
 *
 * - Exporta lo que la grid tiene filtrado y ordenado: con remoteOperations el
 *   exportador pide al servidor TODAS las filas que cumplen los filtros por columna
 *   y el buscador (extraParams del store), no solo la página visible.
 * - Fechas en hora Colombia (customizeCellFechas); booleanos como SI/NO; los campos
 *   de `moneyFields` salen como número con formato de pesos (no como texto "$ 1.234")
 *   y los de `numberFields` como número sin moneda (cantidades). Hace falta decirlo
 *   columna por columna porque un `customize-text` en la grid (formatCOP, toLocaleString…)
 *   llega al Excel como texto y entonces no se puede sumar ni filtrar por monto.
 * - `extraColumns`: columnas que la grid tiene ocultas pero deben salir en el Excel
 *   (p.ej. las presentaciones del catálogo, o el Costo de Ventas). Se escriben al final
 *   con los datos de cada fila, SIN tocar las columnas de la grid. Si el usuario ya
 *   activó esa columna desde el selector, sale normal y no se duplica. Las que estén
 *   en `moneyFields` salen con formato de pesos, igual que las de la grid.
 * - `topLeftCell`: para las hojas que llevan encabezado propio antes de la tabla
 *   (Inventario valorizado escribe el total y la bodega en las primeras filas).
 * - `prepararLibro` / `completarLibro`: para los reportes que son más que una grilla.
 *   El Cierre diario tiene seis bloques además del detalle de pagos y ninguno salía al
 *   Excel. Se reciben hojas en el orden en que se crean: `prepararLibro` escribe las que
 *   van ANTES de la grilla y `completarLibro` las de después.
 * - `fileName` puede ser una función: se evalúa AL TERMINAR, cuando `customizeCell`
 *   ya recorrió las filas (sirve para nombrar el archivo con la marca exportada).
 * - Nunca queda muda: si la lista está cargando avisa que espere; si la carga de la
 *   exportación falla, o no termina, muestra el motivo. (La promesa de exportDataGrid
 *   de DevExtreme 23 nunca se rechaza: se escucha `dataErrorOccurred` de la grid.)
 *
 * @param {object} e evento onExporting de la grid (o { component })
 * @param {{sheetName?: string, fileName: string|(() => string), extraColumns?: Array<{dataField?: string, header: string, width?: number, value: (row: object) => any}>, moneyFields?: string[], numberFields?: string[], topLeftCell?: {row: number, column: number}, prepararHoja?: (ws: object) => void, prepararLibro?: (wb: object) => void, completarLibro?: (wb: object) => void, customizeCell?: Function}} opts
 * @returns {Promise<string|null>} nombre del archivo guardado, o null si no se generó
 */
export function exportGridToExcel(e, { sheetName = "Datos", fileName, extraColumns = [], moneyFields = [], numberFields = [], topLeftCell, prepararHoja, prepararLibro, completarLibro, customizeCell } = {}) {
	const grid = e.component;
	const ds = grid.getDataSource?.();
	if (ds && typeof ds.isLoading === "function" && ds.isLoading()) {
		showWarning("La lista todavía está cargando. Espere un momento y vuelva a exportar.");
		return Promise.resolve(null);
	}

	// Columnas extra que hoy NO se ven en la grid (las visibles ya salen solas).
	const extras = extraColumns.filter((c) => !c.dataField || grid.columnOption(c.dataField, "visible") !== true);
	const filasDatos = new Map(); // fila de Excel → datos de la fila de la grid
	let filaEncabezado = null;

	let quitarEscucha = () => {};
	let temporizador = null;
	const limpiar = () => {
		quitarEscucha();
		if (temporizador) clearTimeout(temporizador);
	};
	const fallaCarga = new Promise((_, reject) => {
		const alFallar = (ev) => reject(Object.assign(new Error("carga fallida"), { causa: ev?.error }));
		grid.on("dataErrorOccurred", alFallar);
		quitarEscucha = () => grid.off("dataErrorOccurred", alFallar);
		temporizador = setTimeout(() => reject(new Error("tiempo agotado")), TIEMPO_MAXIMO_MS);
	});

	const armar = () => {
		const workbook = new Workbook();
		if (prepararLibro) prepararLibro(workbook);
		const worksheet = workbook.addWorksheet(sheetName);
		if (prepararHoja) prepararHoja(worksheet);
		return exportDataGrid({
			component: grid,
			worksheet,
			...(topLeftCell ? { topLeftCell } : {}),
			customizeCell: (args) => {
				const { gridCell, excelCell } = args;
				customizeCellFechas(args);
				if (gridCell?.rowType === "data") {
					if (typeof gridCell.value === "boolean") excelCell.value = gridCell.value ? "SI" : "NO";
					const campo = gridCell.column?.dataField;
					const formato = campo && (moneyFields.includes(campo) ? FORMATO_PESOS : numberFields.includes(campo) ? FORMATO_NUMERO : null);
					if (formato && gridCell.value !== null && gridCell.value !== undefined && gridCell.value !== "") {
						const n = Number(gridCell.value);
						if (Number.isFinite(n)) {
							excelCell.value = n;
							excelCell.numFmt = formato;
						}
					}
				}
				if (customizeCell) customizeCell(args);
				if (extras.length && gridCell && excelCell) {
					const fila = excelCell.fullAddress?.row ?? excelCell.row;
					if (gridCell.rowType === "header" && filaEncabezado === null) filaEncabezado = fila;
					if (gridCell.rowType === "data" && !filasDatos.has(fila)) filasDatos.set(fila, gridCell.data);
				}
			},
		}).then((rango) => {
			if (extras.length && rango?.to) {
				const primera = rango.to.column + 1;
				extras.forEach((c, i) => {
					const col = primera + i;
					if (filaEncabezado !== null) {
						const celda = worksheet.getRow(filaEncabezado).getCell(col);
						celda.value = c.header;
						const anterior = worksheet.getRow(filaEncabezado).getCell(col - 1);
						if (anterior?.style) celda.style = { ...anterior.style };
					}
					const formato = c.dataField && (moneyFields.includes(c.dataField) ? FORMATO_PESOS : numberFields.includes(c.dataField) ? FORMATO_NUMERO : null);
					for (const [fila, datos] of filasDatos) {
						const v = c.value(datos || {});
						const celda = worksheet.getRow(fila).getCell(col);
						celda.value = v === undefined || v === null ? "" : v;
						if (formato && typeof celda.value === "number") celda.numFmt = formato;
					}
					worksheet.getColumn(col).width = c.width || 40;
				});
			}
			if (completarLibro) completarLibro(workbook);
			return workbook.xlsx.writeBuffer();
		});
	};

	let exportacion;
	try {
		exportacion = armar();
	} catch (err) {
		// Falla síncrona (p.ej. al armar el libro): no dejar escuchas ni temporizadores colgados
		limpiar();
		console.error("Exportación a Excel fallida", err);
		showError("No se pudo generar el archivo de Excel. Intente de nuevo.");
		return Promise.resolve(null);
	}

	return Promise.race([exportacion, fallaCarga])
		.then((buffer) => {
			const name = typeof fileName === "function" ? fileName() : fileName;
			saveAs(new Blob([buffer], { type: "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" }), name);
			return name;
		})
		.catch((err) => {
			// dataErrorOccurred trae el Error de dx.js, que guarda el de axios en .causa
			const ax = err?.causa?.causa;
			// Sesión vencida: api.js ya llevó al ingreso; un aviso aquí quedaría encima del login
			if (ax?.response?.status === 401) return null;
			console.error("Exportación a Excel fallida", err);
			let msg = "No se pudo generar el archivo de Excel. Intente de nuevo.";
			if (err?.message === "tiempo agotado") msg = "No se pudo generar el archivo de Excel: la lista no terminó de cargar. Intente de nuevo.";
			else if (ax) msg = mensajeDeError(ax, "No se pudo generar el archivo de Excel.");
			else if (err?.message === "carga fallida") msg = "No se pudo generar el archivo de Excel: falló la carga de la lista. Intente de nuevo.";
			showError(escapeHtml(msg));
			return null;
		})
		.finally(limpiar);
}

/** Texto apto para nombre de archivo: sin caracteres prohibidos en Windows y sin espacios. */
export function nombreParaArchivo(texto) {
	return String(texto ?? "")
		.trim()
		.replace(/[\\/:*?"<>|]+/g, "")
		.replace(/\s+/g, "_");
}

export default exportGridToExcel;
