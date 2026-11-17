import api from "@/utils/api";

// Simple in-memory cache for classifier types and classifiers.
// Shapes returned mimic the legacy _clasificador.js (nombre, codigo, descripcion, etc.)
let _types = null;
let _typesPromise = null;
const _classifiersByType = new Map();
const _classifiersPromises = new Map();

function mapType(t) {
	return {
		id: t.id,
		codigo: t.code,
		nombre: t.name,
		activo: t.isActive,
		jerarquico: t.isHierarchical,
		scope: t.scope
	};
}

function mapClassifier(c) {
	return {
		id: c.id,
		nombre: c.name,
		codigo: c.code,
		descripcion: c.description,
		padreId: c.parentId,
		tipoId: c.typeId,
		activo: c.isActive,
		sortOrder: c.sortOrder
	};
}

export async function getTypes({ force = false } = {}) {
	if (!force && _types) return _types;
	if (!force && _typesPromise) return _typesPromise;
	_typesPromise = api()
		.get("/api/v1/ClassifierTypes")
		.then(r => {
			_types = (r.data?.items || []).map(mapType);
			_typesPromise = null;
			return _types;
		})
		.catch(err => {
			_typesPromise = null;
			throw err;
		});
	return _typesPromise;
}

export function clearClassifierCache() {
	_types = null;
	_typesPromise = null;
	_classifiersByType.clear();
	_classifiersPromises.clear();
}

export async function getTypeById(id) {
	const list = await getTypes();
	return list.find(t => t.id == id);
}

export async function getTypeByCodeOrName(codeOrName) {
	if (!codeOrName) return null;
	const list = await getTypes();
	return list.find(t => t.codigo === codeOrName || t.nombre === codeOrName);
}

async function fetchClassifiersByTypeIds(typeIds) {
	if (!typeIds || !typeIds.length) return [];
	const body = { typeIds, activeOnly: true };
	const r = await api().post("/api/v1/Classifiers/query", body);
	return (r.data?.items || []).map(mapClassifier);
}

export async function getClassifiersByTypeId(typeId, { force = false } = {}) {
	if (!typeId) return [];
	if (!force && _classifiersByType.has(typeId)) return _classifiersByType.get(typeId);
	if (!force && _classifiersPromises.has(typeId)) return _classifiersPromises.get(typeId);
	const p = fetchClassifiersByTypeIds([typeId])
		.then(list => {
			_classifiersByType.set(typeId, list);
			_classifiersPromises.delete(typeId);
			return list;
		})
		.catch(err => {
			_classifiersPromises.delete(typeId);
			throw err;
		});
	_classifiersPromises.set(typeId, p);
	return p;
}

export async function getClassifiersByTypeName(codeOrName, opts = {}) {
	const tipo = await getTypeByCodeOrName(codeOrName);
	if (!tipo) return [];
	return getClassifiersByTypeId(tipo.id, opts);
}

export async function getClassifierById(id) {
	if (!id) return null;
	for (const list of _classifiersByType.values()) {
		const found = list.find(c => c.id == id);
		if (found) return found;
	}
	const r = await api().get(`/api/v1/Classifiers/${id}`);
	return mapClassifier(r.data);
}

export async function preloadTypesAndClassifiers({ typeNames = [], force = false } = {}) {
	const types = await getTypes({ force });
	const targets = [];
	for (const n of typeNames) {
		const t = types.find(x => x.codigo === n || x.nombre === n);
		if (t) targets.push(t.id);
	}
	if (targets.length) await Promise.all(targets.map(id => getClassifiersByTypeId(id, { force })));
	return { types, classifiers: targets.map(id => _classifiersByType.get(id) || []) };
}

export default {
	getTypes,
	getTypeById,
	getTypeByCodeOrName,
	getClassifiersByTypeId,
	getClassifiersByTypeName,
	getClassifierById,
	preloadTypesAndClassifiers,
	clear: clearClassifierCache
};
