/**************************************************************************/
/*  physics_direct_space_state_2d.cpp                                     */
/**************************************************************************/
/*                         This file is part of:                          */
/*                             GODOT ENGINE                               */
/*                        https://godotengine.org                         */
/**************************************************************************/
/* Copyright (c) 2014-present Godot Engine contributors (see AUTHORS.md). */
/* Copyright (c) 2007-2014 Juan Linietsky, Ariel Manzur.                  */
/*                                                                        */
/* Permission is hereby granted, free of charge, to any person obtaining  */
/* a copy of this software and associated documentation files (the        */
/* "Software"), to deal in the Software without restriction, including    */
/* without limitation the rights to use, copy, modify, merge, publish,    */
/* distribute, sublicense, and/or sell copies of the Software, and to     */
/* permit persons to whom the Software is furnished to do so, subject to  */
/* the following conditions:                                              */
/*                                                                        */
/* The above copyright notice and this permission notice shall be         */
/* included in all copies or substantial portions of the Software.        */
/*                                                                        */
/* THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,        */
/* EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF     */
/* MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. */
/* IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY   */
/* CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,   */
/* TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE      */
/* SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.                 */
/**************************************************************************/

#include "physics_direct_space_state_2d.h"

#include "core/object/class_db.h"
#include "core/variant/typed_array.h"
#include "scene/main/canvas_item.h"

PhysicsDirectSpaceState2D::QueryTransformDerivation::QueryTransformDerivation(ObjectID p_canvas_item) {
	if (p_canvas_item.is_null()) {
		return;
	}
	const CanvasItem *item = Object::cast_to<CanvasItem>(ObjectDB::get_instance(p_canvas_item));
	has_canvas_item = item != nullptr;
	const CanvasItem *parent = item ? item->get_parent_item() : nullptr;
	if (parent) {
		parent_global = parent->get_global_transform();
		parent_inverse = parent_global.affine_inverse();
		enabled = true;
	}
}

void PhysicsRayQueryResult2D::_bind_methods() {
	ClassDB::bind_method(D_METHOD("get_position"), &PhysicsRayQueryResult2D::get_position);
	ClassDB::bind_method(D_METHOD("get_normal"), &PhysicsRayQueryResult2D::get_normal);
	ClassDB::bind_method(D_METHOD("get_rid"), &PhysicsRayQueryResult2D::get_rid);
	ClassDB::bind_method(D_METHOD("get_collider_id"), &PhysicsRayQueryResult2D::get_collider_id);
	ClassDB::bind_method(D_METHOD("get_collider"), &PhysicsRayQueryResult2D::get_collider);
	ClassDB::bind_method(D_METHOD("get_shape"), &PhysicsRayQueryResult2D::get_shape);
}

void PhysicsShapeQueryResults2D::_bind_methods() {
	ClassDB::bind_method(D_METHOD("get_collision_count"), &PhysicsShapeQueryResults2D::get_collision_count);
	ClassDB::bind_method(D_METHOD("get_rid", "index"), &PhysicsShapeQueryResults2D::get_rid);
	ClassDB::bind_method(D_METHOD("get_collider_id", "index"), &PhysicsShapeQueryResults2D::get_collider_id);
	ClassDB::bind_method(D_METHOD("get_collider", "index"), &PhysicsShapeQueryResults2D::get_collider);
	ClassDB::bind_method(D_METHOD("get_shape", "index"), &PhysicsShapeQueryResults2D::get_shape);
}

void PhysicsShapeRestInfo2D::_bind_methods() {
	ClassDB::bind_method(D_METHOD("get_point"), &PhysicsShapeRestInfo2D::get_point);
	ClassDB::bind_method(D_METHOD("get_normal"), &PhysicsShapeRestInfo2D::get_normal);
	ClassDB::bind_method(D_METHOD("get_rid"), &PhysicsShapeRestInfo2D::get_rid);
	ClassDB::bind_method(D_METHOD("get_collider_id"), &PhysicsShapeRestInfo2D::get_collider_id);
	ClassDB::bind_method(D_METHOD("get_shape"), &PhysicsShapeRestInfo2D::get_shape);
	ClassDB::bind_method(D_METHOD("get_linear_velocity"), &PhysicsShapeRestInfo2D::get_linear_velocity);
}

void PhysicsShapeCastResult2D::_bind_methods() {
	ClassDB::bind_method(D_METHOD("get_closest_safe"), &PhysicsShapeCastResult2D::get_closest_safe);
	ClassDB::bind_method(D_METHOD("get_closest_unsafe"), &PhysicsShapeCastResult2D::get_closest_unsafe);
}

Ref<PhysicsRayQueryResult2D> PhysicsDirectSpaceState2D::_intersect_ray(RequiredParam<PhysicsRayQueryParameters2D> rp_ray_query) {
	EXTRACT_PARAM_OR_FAIL_V(p_ray_query, rp_ray_query, Ref<PhysicsRayQueryResult2D>());

	PS2DT::RayResult result;
	bool res = intersect_ray(p_ray_query->get_parameters(), result);

	if (!res) {
		return Ref<PhysicsRayQueryResult2D>();
	}

	Ref<PhysicsRayQueryResult2D> ref_result;
	ref_result.instantiate();
	ref_result->result = result;

	return ref_result;
}

Ref<PhysicsShapeQueryResults2D> PhysicsDirectSpaceState2D::_intersect_point(RequiredParam<PhysicsPointQueryParameters2D> rp_point_query, int p_max_results) {
	EXTRACT_PARAM_OR_FAIL_V(p_point_query, rp_point_query, Ref<PhysicsShapeQueryResults2D>());
	ERR_FAIL_COND_V(p_max_results < 0, Ref<PhysicsShapeQueryResults2D>());

	Vector<PS2DT::ShapeResult> ret;
	ret.resize(p_max_results);

	int rc = intersect_point(p_point_query->get_parameters(), ret.ptrw(), ret.size());

	if (rc == 0) {
		return Ref<PhysicsShapeQueryResults2D>();
	}

	Ref<PhysicsShapeQueryResults2D> results;
	results.instantiate();
	results->results.resize(rc);
	PS2DT::ShapeResult *w = results->results.ptrw();
	for (int i = 0; i < rc; i++) {
		w[i] = ret[i];
	}
	return results;
}

Ref<PhysicsShapeQueryResults2D> PhysicsDirectSpaceState2D::_intersect_shape(RequiredParam<PhysicsShapeQueryParameters2D> rp_shape_query, int p_max_results) {
	EXTRACT_PARAM_OR_FAIL_V(p_shape_query, rp_shape_query, Ref<PhysicsShapeQueryResults2D>());
	ERR_FAIL_COND_V(p_max_results < 0, Ref<PhysicsShapeQueryResults2D>());

	Vector<PS2DT::ShapeResult> sr;
	sr.resize(p_max_results);
	int rc = intersect_shape(p_shape_query->get_parameters(), sr.ptrw(), sr.size());
	Ref<PhysicsShapeQueryResults2D> results;
	results.instantiate();
	results->results.resize(rc);
	PS2DT::ShapeResult *w = results->results.ptrw();
	for (int i = 0; i < rc; i++) {
		w[i] = sr[i];
	}

	return results;
}

Ref<PhysicsShapeCastResult2D> PhysicsDirectSpaceState2D::_cast_motion(RequiredParam<PhysicsShapeQueryParameters2D> rp_shape_query) {
	EXTRACT_PARAM_OR_FAIL_V(p_shape_query, rp_shape_query, Ref<PhysicsShapeCastResult2D>());

	Ref<PhysicsShapeCastResult2D> result;
	result.instantiate();
	bool res = cast_motion(p_shape_query->get_parameters(), result->closest_safe, result->closest_unsafe, &result->rest);
	if (!res) {
		return Ref<PhysicsShapeCastResult2D>();
	}
	return result;
}

TypedArray<Vector2> PhysicsDirectSpaceState2D::_collide_shape(RequiredParam<PhysicsShapeQueryParameters2D> p_shape_query, int p_max_results) {
	EXTRACT_PARAM_OR_FAIL_V(shape_query, p_shape_query, TypedArray<Vector2>());

	Vector<Vector2> ret;
	ret.resize(p_max_results * 2);
	int rc = 0;
	bool res = collide_shape(shape_query->get_parameters(), ret.ptrw(), p_max_results, rc);
	if (!res) {
		return TypedArray<Vector2>();
	}
	TypedArray<Vector2> r;
	r.resize(rc * 2);
	for (int i = 0; i < rc * 2; i++) {
		r[i] = ret[i];
	}
	return r;
}

Ref<PhysicsShapeRestInfo2D> PhysicsDirectSpaceState2D::_get_rest_info(RequiredParam<PhysicsShapeQueryParameters2D> rp_shape_query) {
	EXTRACT_PARAM_OR_FAIL_V(p_shape_query, rp_shape_query, Ref<PhysicsShapeRestInfo2D>());

	PS2DT::ShapeRestInfo sri;

	bool res = rest_info(p_shape_query->get_parameters(), &sri);
	if (!res) {
		return Ref<PhysicsShapeRestInfo2D>();
	}

	Ref<PhysicsShapeRestInfo2D> rest;
	rest.instantiate();
	rest->rest = sri;

	return rest;
}

bool PhysicsDirectSpaceState2D::_intersect_ray_into(RequiredParam<PhysicsRayQueryParameters2D> p_ray_query, RequiredParam<PhysicsIntersectRayResult2D> p_result) {
	EXTRACT_PARAM_OR_FAIL_V(ray_query, p_ray_query, false);
	EXTRACT_PARAM_OR_FAIL_V(result, p_result, false);

	return intersect_ray(ray_query->get_parameters(), result->result);
}

bool PhysicsDirectSpaceState2D::_intersect_point_into(RequiredParam<PhysicsPointQueryParameters2D> p_point_query, RequiredParam<PhysicsIntersectPointResult2D> p_result) {
	EXTRACT_PARAM_OR_FAIL_V(point_query, p_point_query, false);
	EXTRACT_PARAM_OR_FAIL_V(result, p_result, false);

	result->intersection_count = intersect_point(point_query->get_parameters(), result->result.ptr(), result->get_max_intersections());

	return result->intersection_count > 0;
}

bool PhysicsDirectSpaceState2D::_intersect_shape_into(RequiredParam<PhysicsShapeQueryParameters2D> p_shape_query, RequiredParam<PhysicsIntersectShapeResult2D> p_result) {
	EXTRACT_PARAM_OR_FAIL_V(shape_query, p_shape_query, false);
	EXTRACT_PARAM_OR_FAIL_V(result, p_result, false);

	result->intersection_count = intersect_shape(shape_query->get_parameters(), result->result.ptr(), result->get_max_intersections());

	return result->intersection_count > 0;
}

bool PhysicsDirectSpaceState2D::_cast_motion_into(RequiredParam<PhysicsShapeQueryParameters2D> p_shape_query, RequiredParam<PhysicsCastMotionResult2D> p_result) {
	EXTRACT_PARAM_OR_FAIL_V(shape_query, p_shape_query, false);
	EXTRACT_PARAM_OR_FAIL_V(result, p_result, false);

	result->safe_fraction = 1.0;
	result->unsafe_fraction = 1.0;

	return cast_motion(shape_query->get_parameters(), result->safe_fraction, result->unsafe_fraction) && result->safe_fraction < 1.0;
}

bool PhysicsDirectSpaceState2D::_collide_shape_into(RequiredParam<PhysicsShapeQueryParameters2D> p_shape_query, RequiredParam<PhysicsCollideShapeResult2D> p_result) {
	EXTRACT_PARAM_OR_FAIL_V(shape_query, p_shape_query, false);
	EXTRACT_PARAM_OR_FAIL_V(result, p_result, false);

	return collide_shape(shape_query->get_parameters(), result->result.ptr(), result->get_max_collisions(), result->collision_count);
}

bool PhysicsDirectSpaceState2D::_get_rest_info_into(RequiredParam<PhysicsShapeQueryParameters2D> p_shape_query, RequiredParam<PhysicsGetRestInfoResult2D> p_result) {
	EXTRACT_PARAM_OR_FAIL_V(shape_query, p_shape_query, false);
	EXTRACT_PARAM_OR_FAIL_V(result, p_result, false);

	return rest_info(shape_query->get_parameters(), &result->result);
}

PhysicsDirectSpaceState2D::PhysicsDirectSpaceState2D() {
}

void PhysicsDirectSpaceState2D::_bind_methods() {
	ClassDB::bind_method(D_METHOD("intersect_ray", "parameters"), &PhysicsDirectSpaceState2D::_intersect_ray);
	ClassDB::bind_method(D_METHOD("intersect_point", "parameters", "max_results"), &PhysicsDirectSpaceState2D::_intersect_point, DEFVAL(32));
	ClassDB::bind_method(D_METHOD("intersect_shape", "parameters", "max_results"), &PhysicsDirectSpaceState2D::_intersect_shape, DEFVAL(32));
	ClassDB::bind_method(D_METHOD("cast_motion", "parameters"), &PhysicsDirectSpaceState2D::_cast_motion);
	ClassDB::bind_method(D_METHOD("collide_shape", "parameters", "max_results"), &PhysicsDirectSpaceState2D::_collide_shape, DEFVAL(32));
	ClassDB::bind_method(D_METHOD("get_rest_info", "parameters"), &PhysicsDirectSpaceState2D::_get_rest_info);

	ClassDB::bind_method(D_METHOD("intersect_ray_into", "parameters", "result"), &PhysicsDirectSpaceState2D::_intersect_ray_into);
	ClassDB::bind_method(D_METHOD("intersect_point_into", "parameters", "result"), &PhysicsDirectSpaceState2D::_intersect_point_into);
	ClassDB::bind_method(D_METHOD("intersect_shape_into", "parameters", "result"), &PhysicsDirectSpaceState2D::_intersect_shape_into);
	ClassDB::bind_method(D_METHOD("cast_motion_into", "parameters", "result"), &PhysicsDirectSpaceState2D::_cast_motion_into);
	ClassDB::bind_method(D_METHOD("collide_shape_into", "parameters", "result"), &PhysicsDirectSpaceState2D::_collide_shape_into);
	ClassDB::bind_method(D_METHOD("get_rest_info_into", "parameters", "result"), &PhysicsDirectSpaceState2D::_get_rest_info_into);
}
